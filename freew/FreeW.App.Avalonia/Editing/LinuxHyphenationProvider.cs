using System.Runtime.InteropServices;
using System.Text;

namespace FreeW.App.Avalonia.Editing;

/// <summary>Optional system UTF-8 hyphenation dictionaries. Nonstandard spelling changes are not display breaks.</summary>
internal sealed class LinuxHyphenationProvider : IDisposable
{
    private static readonly Lazy<LinuxHyphenationProvider?> Instance = new(Create);
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _paths;
    private readonly Dictionary<string, IntPtr> _dictionaries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Language, string Culture), string?> _languages = [];
    private readonly Dictionary<(string Language, string Word), IReadOnlyList<int>?> _cache = [];

    private LinuxHyphenationProvider(Dictionary<string, string> paths) => _paths = paths;

    internal static LinuxHyphenationProvider? Default => Instance.Value;

    private static LinuxHyphenationProvider? Create()
    {
        const string directory = "/usr/share/hyphen";
        if (!OperatingSystem.IsLinux() || !Directory.Exists(directory)) return null;
        try
        {
            var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in Directory.EnumerateFiles(directory, "hyph_*.dic").Order(StringComparer.Ordinal))
            {
                using var reader = File.OpenText(path);
                if (!string.Equals(reader.ReadLine()?.Trim(), "UTF-8", StringComparison.OrdinalIgnoreCase)) continue;
                paths.TryAdd(Path.GetFileNameWithoutExtension(path)[5..], path);
            }
            if (paths.Count == 0) return null;
            var provider = new LinuxHyphenationProvider(paths);
            AppDomain.CurrentDomain.ProcessExit += (_, _) => provider.Dispose();
            return provider;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal IReadOnlyList<int>? BreakPoints(string word, string? language)
    {
        if (word.Length < 5 || word.Any(c => !char.IsLetter(c) || c is >= '\ufb00' and <= '\ufb06')
            || !word.IsNormalized(NormalizationForm.FormC)) return null;
        var lower = word.ToLowerInvariant();
        if (lower.Length != word.Length) return null;
        var bytes = Encoding.UTF8.GetBytes(lower);
        if (bytes.Length > 64) return null;
        lock (_gate)
        {
            var languageKey = (language ?? "", System.Globalization.CultureInfo.CurrentCulture.Name);
            if (!_languages.TryGetValue(languageKey, out var selected))
                _languages[languageKey] = selected = LinuxSystemSpellingProvider.ResolveLanguage(
                    language, languageKey.Item2, _paths.Keys.ToArray());
            if (selected is null) return null;
            var key = (selected, lower);
            if (_cache.TryGetValue(key, out var cached)) return cached;
            if (!_dictionaries.TryGetValue(selected, out var dictionary))
            {
                try { dictionary = Native.Load(_paths[selected]); }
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
