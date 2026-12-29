using System.Runtime.InteropServices;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

internal static class SystemSpellingProvider
{
    internal static IProofingSpellingProvider? Create() =>
        OperatingSystem.IsMacOS() ? new MacSystemSpellingProvider(new MacSpellChecker())
        : OperatingSystem.IsLinux() ? LinuxSystemSpellingProvider.Default
        : null;
}

internal interface IMacSpellChecker
{
    bool IsMainThread { get; }
    ProofingSpellingResult? Check(string word, string? languageTag);
}

/// <summary>AppKit is main-thread-only. Unavailable checks let the portable planner use its fallback.</summary>
internal sealed class MacSystemSpellingProvider(IMacSpellChecker checker) : IProofingSpellingProvider
{
    private readonly Dictionary<(string Word, string? Language), ProofingSpellingResult> _cache = [];

    public ProofingSpellingResult? Check(string word, string? languageTag)
    {
        if (string.IsNullOrWhiteSpace(word) || !checker.IsMainThread)
            return null;

        var key = (word, languageTag);
        if (_cache.TryGetValue(key, out var cached))
            return cached;
        var result = checker.Check(word, languageTag);
        if (result is not null)
        {
            if (_cache.Count >= 8192)
                _cache.Clear();
            _cache[key] = result;
        }
        return result;
    }
}

/// <summary>
/// Minimal Objective-C bridge for NSSpellChecker. NSRange consists of two NSUInteger values on both
/// supported 64-bit macOS architectures. Its 16-byte integer return uses objc_msgSend on arm64
/// and x64. No Objective-C objects escape the autorelease pool.
/// </summary>
internal sealed class MacSpellChecker : IMacSpellChecker
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    private const string SystemLibrary = "/usr/lib/libSystem.B.dylib";
    private static readonly Lazy<bool> AppKitLoaded = new(() =>
        NativeLibrary.TryLoad("/System/Library/Frameworks/AppKit.framework/AppKit", out _));
    private string[]? _languages;
    private bool _initialized;
    private IntPtr _checker;

    public bool IsMainThread
    {
        get
        {
            if (!OperatingSystem.IsMacOS())
                return false;
            try { return Native.PthreadMain() != 0; }
            catch (Exception ex) when (IsUnavailable(ex)) { return false; }
        }
    }

    public ProofingSpellingResult? Check(string word, string? languageTag)
    {
        if (!IsMainThread || string.IsNullOrEmpty(word))
            return null;

        try
        {
            var pool = Native.PoolPush();
            try
            {
                if (!_initialized)
                {
                    if (!AppKitLoaded.Value)
                        return null;
                    var cls = Native.GetClass("NSSpellChecker");
                    if (cls == IntPtr.Zero)
                        return null;
                    _checker = Native.Send(cls, Selector("sharedSpellChecker"));
                    if (_checker == IntPtr.Zero)
                        return null;
                    _languages = ReadStrings(Native.Send(_checker, Selector("availableLanguages")), int.MaxValue);
                    _initialized = true;
                }

                string? language = null;
                if (!string.IsNullOrWhiteSpace(languageTag))
                {
                    language = FindLanguage(_languages ?? [], languageTag);
                    if (language is null)
                        return null;
                }

                var text = MakeString(word);
                var nativeLanguage = language is null ? IntPtr.Zero : MakeString(language);
                if (text == IntPtr.Zero || (language is not null && nativeLanguage == IntPtr.Zero))
                    return null;
                var range = Native.CheckSpelling(_checker,
                    Selector("checkSpellingOfString:startingAt:language:wrap:inSpellDocumentWithTag:wordCount:"),
                    text, 0, nativeLanguage, 0, 0, IntPtr.Zero);
                // NSNotFound is NSIntegerMax, not NSUIntegerMax.
                if (range.Location == (nuint)nint.MaxValue)
                    return new ProofingSpellingResult(true, []);
                if (!IsValidRange(range.Location, range.Length, word.Length))
                    return null;

                var guesses = Native.Guesses(_checker,
                    Selector("guessesForWordRange:inString:language:inSpellDocumentWithTag:"),
                    range, text, nativeLanguage, 0);
                return new ProofingSpellingResult(false, ReadStrings(guesses, 10));
            }
            finally
            {
                Native.PoolPop(pool);
            }
        }
        catch (Exception ex) when (IsUnavailable(ex))
        {
            return null;
        }
    }

    internal static bool IsValidRange(nuint location, nuint length, int utf16Length) =>
        utf16Length >= 0 && length > 0 && location <= (nuint)utf16Length && length <= (nuint)utf16Length - location;

    internal static string? FindLanguage(IEnumerable<string> available, string requested)
    {
        static string Normalize(string language) => language.Replace('-', '_');
        var languages = available.ToArray();
        var normalized = Normalize(requested);
        var exact = languages.FirstOrDefault(language =>
            string.Equals(Normalize(language), normalized, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
            return exact;
        // AppKit may expose a language without a region. Use that dictionary for a regional
        // request only when the neutral dictionary is actually available.
        var separator = normalized.IndexOf('_');
        return separator <= 0 ? null : languages.FirstOrDefault(language =>
            string.Equals(language, normalized[..separator], StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsUnavailable(Exception ex) =>
        ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;

    private static IntPtr Selector(string name) => Native.RegisterSelector(name);

    private static IntPtr MakeString(string value)
    {
        var chars = Marshal.StringToHGlobalUni(value);
        try
        {
            return Native.StringWithCharacters(Native.GetClass("NSString"),
                Selector("stringWithCharacters:length:"), chars, (nuint)value.Length);
        }
        finally
        {
            Marshal.FreeHGlobal(chars);
        }
    }

    private static string[] ReadStrings(IntPtr array, int limit)
    {
        if (array == IntPtr.Zero)
            return [];
        var count = Native.Count(array, Selector("count"));
        var result = new List<string>();
        for (nuint i = 0; i < count && i < (nuint)limit; i++)
        {
            var item = Native.Item(array, Selector("objectAtIndex:"), i);
            var utf8 = item == IntPtr.Zero ? IntPtr.Zero : Native.Send(item, Selector("UTF8String"));
            if (utf8 != IntPtr.Zero && Marshal.PtrToStringUTF8(utf8) is { Length: > 0 } value)
                result.Add(value);
        }
        return result.ToArray();
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRange
    {
        internal nuint Location;
        internal nuint Length;
    }

    private static class Native
    {
        [DllImport(SystemLibrary, EntryPoint = "pthread_main_np")]
        internal static extern int PthreadMain();
        [DllImport(ObjC, EntryPoint = "objc_getClass")]
        internal static extern IntPtr GetClass(string name);
        [DllImport(ObjC, EntryPoint = "sel_registerName")]
        internal static extern IntPtr RegisterSelector(string name);
        [DllImport(ObjC, EntryPoint = "objc_autoreleasePoolPush")]
        internal static extern IntPtr PoolPush();
        [DllImport(ObjC, EntryPoint = "objc_autoreleasePoolPop")]
        internal static extern void PoolPop(IntPtr pool);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        internal static extern IntPtr Send(IntPtr receiver, IntPtr selector);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        internal static extern IntPtr StringWithCharacters(IntPtr receiver, IntPtr selector, IntPtr chars, nuint length);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        internal static extern nuint Count(IntPtr receiver, IntPtr selector);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        internal static extern IntPtr Item(IntPtr receiver, IntPtr selector, nuint index);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        internal static extern NativeRange CheckSpelling(IntPtr receiver, IntPtr selector,
            IntPtr text, nint start, IntPtr language, byte wrap, nint tag, IntPtr wordCount);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        internal static extern IntPtr Guesses(IntPtr receiver, IntPtr selector,
            NativeRange range, IntPtr text, IntPtr language, nint tag);
    }
}
