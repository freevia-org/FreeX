using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace FreeW.App.Avalonia.Editing;

/// <summary>Optional system hyphenation dictionaries. Nonstandard spelling changes are not display breaks.</summary>
internal sealed class LinuxHyphenationProvider : IDisposable
{
    private static readonly Lazy<LinuxHyphenationProvider?> Instance = new(Create);
    private readonly object _gate = new();
    private sealed record DictionaryFile(string Path, Encoding Encoding);
    private readonly Dictionary<string, DictionaryFile> _paths;
    private readonly Dictionary<string, IntPtr> _dictionaries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Language, string Culture), string?> _languages = [];
    private readonly Dictionary<(string Language, string Word), IReadOnlyList<int>?> _cache = [];

    private LinuxHyphenationProvider(Dictionary<string, DictionaryFile> paths) => _paths = paths;

    internal static LinuxHyphenationProvider? Default => Instance.Value;

    private static LinuxHyphenationProvider? Create()
    {
        const string directory = "/usr/share/hyphen";
        if (!OperatingSystem.IsLinux() || !Directory.Exists(directory)) return null;
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var paths = new Dictionary<string, DictionaryFile>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in Directory.EnumerateFiles(directory, "hyph_*.dic").Order(StringComparer.Ordinal))
            {
                var header = File.ReadLines(path, Encoding.ASCII).FirstOrDefault();
                if (DictionaryEncoding(header) is not { } encoding) continue;
                paths.TryAdd(Path.GetFileNameWithoutExtension(path)[5..], new(path, encoding));
            }
            if (paths.Count == 0) return null;
            var provider = new LinuxHyphenationProvider(paths);
            AppDomain.CurrentDomain.ProcessExit += (_, _) => provider.Dispose();
            return provider;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static Encoding? DictionaryEncoding(string? header)
    {
        if (string.IsNullOrWhiteSpace(header)) return null;
        var name = header.Trim();
        if (name == "UTF-8") return new UTF8Encoding(false, true);
        // libhyphen treats only the exact UTF-8 marker as multibyte. Other dictionaries
        // must use a single-byte encoding so source offsets remain unambiguous.
        if (name.StartsWith("ISO8859-", StringComparison.OrdinalIgnoreCase))
            name = "iso-8859-" + name[8..];
        try
        {
            var encoding = Encoding.GetEncoding(name, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            return encoding.IsSingleByte ? encoding : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return null; }
    }

    internal IReadOnlyList<int>? BreakPoints(string word, string? language)
    {
        if (word.Length < 5 || word.Any(c => !char.IsLetter(c) || c is >= '\ufb00' and <= '\ufb06')
            || !word.IsNormalized(NormalizationForm.FormC)) return null;
        lock (_gate)
        {
            var languageKey = (language ?? "", System.Globalization.CultureInfo.CurrentCulture.Name);
            if (!_languages.TryGetValue(languageKey, out var selected))
                _languages[languageKey] = selected = LinuxSystemSpellingProvider.ResolveLanguage(
                    language, languageKey.Item2, _paths.Keys.ToArray());
            if (selected is null) return null;
            var lower = LowerForDictionary(word, selected);
            if (lower.Length != word.Length) return null;
            var key = (selected, lower);
            if (_cache.TryGetValue(key, out var cached)) return cached;
            var encoding = _paths[selected].Encoding;
            byte[] bytes;
            try { bytes = encoding.GetBytes(lower); }
            catch (EncoderFallbackException) { return null; }
            if ((encoding.IsSingleByte && bytes.Length != lower.Length) || bytes.Length > 64) return null;
            if (!_dictionaries.TryGetValue(selected, out var dictionary))
            {
                try { dictionary = Native.Load(_paths[selected].Path); }
                catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
                { dictionary = IntPtr.Zero; }
                _dictionaries[selected] = dictionary;
            }
            if (dictionary == IntPtr.Zero) return null;

            var hyphens = new byte[bytes.Length + 5];
            var result = Native.Hyphenate(dictionary, bytes, bytes.Length, hyphens, IntPtr.Zero,
                out var replacements, out var positions, out var cuts);
            try
            {
                if (result != 0) return null;
                var breaks = new List<int>();
                var runeIndex = 0;
                var utf16 = 0;
                foreach (var rune in lower.EnumerateRunes())
                {
                    utf16 += rune.Utf16SequenceLength;
                    if ((hyphens[runeIndex] & 1) != 0 && utf16 < word.Length
                        && (replacements == IntPtr.Zero || Marshal.ReadIntPtr(replacements, runeIndex * IntPtr.Size) == IntPtr.Zero))
                        breaks.Add(utf16);
                    runeIndex++;
                }
                if (_cache.Count >= 8192) _cache.Clear();
                return _cache[key] = breaks.ToArray();
            }
            finally
            {
                if (replacements != IntPtr.Zero)
                {
                    for (var i = 0; i < bytes.Length; i++)
                        Native.Free(Marshal.ReadIntPtr(replacements, i * IntPtr.Size));
                    Native.Free(replacements);
                }
                Native.Free(positions);
                Native.Free(cuts);
            }
        }
    }

    internal static string LowerForDictionary(string word, string dictionaryLanguage)
    {
        // Dictionary patterns follow the language's casing, notably Turkish dotted and dotless I.
        try
        {
            var culture = CultureInfo.GetCultureInfo(dictionaryLanguage.Replace('_', '-'));
            return word.ToLower(culture);
        }
        catch (CultureNotFoundException)
        {
            return word.ToLowerInvariant();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var dictionary in _dictionaries.Values)
                if (dictionary != IntPtr.Zero) Native.Unload(dictionary);
            _dictionaries.Clear();
            _languages.Clear();
            _cache.Clear();
        }
    }

    private static class Native
    {
        [DllImport("libhyphen.so.0", EntryPoint = "hnj_hyphen_load")]
        internal static extern IntPtr Load([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
        [DllImport("libhyphen.so.0", EntryPoint = "hnj_hyphen_free")]
        internal static extern void Unload(IntPtr dictionary);
        [DllImport("libhyphen.so.0", EntryPoint = "hnj_hyphen_hyphenate2")]
        internal static extern int Hyphenate(IntPtr dictionary, byte[] word, int length, [Out] byte[] hyphens,
            IntPtr hyphenated, out IntPtr replacements, out IntPtr positions, out IntPtr cuts);
        [DllImport("libc.so.6", EntryPoint = "free")]
        internal static extern void Free(IntPtr pointer);
    }
}
