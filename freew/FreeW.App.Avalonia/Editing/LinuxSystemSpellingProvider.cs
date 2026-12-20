using System.Globalization;
using System.Runtime.InteropServices;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

/// <summary>Optional Enchant dictionary integration. Missing libraries or languages use the portable catalog.</summary>
internal sealed class LinuxSystemSpellingProvider : IProofingSpellingProvider, IDisposable
{
    private static readonly Lazy<LinuxSystemSpellingProvider?> Instance = new(Create);
    private readonly object _gate = new();
    private readonly Dictionary<string, IntPtr> _dictionaries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Language, string Word), ProofingSpellingResult?> _cache = [];
    private IntPtr _broker;

    private LinuxSystemSpellingProvider(IntPtr broker) => _broker = broker;

    internal static LinuxSystemSpellingProvider? Default => Instance.Value;

    private static LinuxSystemSpellingProvider? Create()
    {
        if (!OperatingSystem.IsLinux())
            return null;
        try
        {
            var broker = Native.BrokerInit();
            if (broker == IntPtr.Zero)
                return null;
            var provider = new LinuxSystemSpellingProvider(broker);
            AppDomain.CurrentDomain.ProcessExit += (_, _) => provider.Dispose();
            return provider;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return null;
        }
    }

    public ProofingSpellingResult? Check(string word, string? languageTag)
    {
        var language = (string.IsNullOrWhiteSpace(languageTag) ? CultureInfo.CurrentCulture.Name : languageTag)
            .Replace('-', '_');
        if (language.Length == 0)
            language = "en_US";

        lock (_gate)
        {
            if (_broker == IntPtr.Zero)
                return null;
            var key = (language, word);
            if (_cache.TryGetValue(key, out var cached))
                return cached;

            if (!_dictionaries.TryGetValue(language, out var dictionary))
            {
                dictionary = Native.RequestDictionary(_broker, language);
                _dictionaries[language] = dictionary;
            }

            ProofingSpellingResult? result = null;
            if (dictionary != IntPtr.Zero)
            {
                var check = Native.Check(dictionary, word, -1);
                if (check == 0)
                    result = new ProofingSpellingResult(true, []);
                else if (check > 0)
                    result = new ProofingSpellingResult(false, GetSuggestions(dictionary, word));
            }

            if (_cache.Count >= 8192)
                _cache.Clear();
            _cache[key] = result;
            return result;
        }
    }

    private static IReadOnlyList<string> GetSuggestions(IntPtr dictionary, string word)
    {
        var list = Native.Suggest(dictionary, word, -1, out var count);
        if (list == IntPtr.Zero)
            return [];
        try
        {
            var suggestions = new List<string>();
            for (var index = 0; index < (count < 10 ? (int)count : 10); index++)
                if (Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(list, index * IntPtr.Size)) is { Length: > 0 } suggestion)
                    suggestions.Add(suggestion);
            return suggestions;
        }
        finally
        {
            Native.FreeSuggestions(dictionary, list);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_broker == IntPtr.Zero)
                return;
            foreach (var dictionary in _dictionaries.Values)
                if (dictionary != IntPtr.Zero)
                    Native.FreeDictionary(_broker, dictionary);
            Native.FreeBroker(_broker);
            _broker = IntPtr.Zero;
            _dictionaries.Clear();
            _cache.Clear();
        }
    }

    private static class Native
    {
        private const string Library = "libenchant-2.so.2";

        [DllImport(Library, EntryPoint = "enchant_broker_init")]
        internal static extern IntPtr BrokerInit();
        [DllImport(Library, EntryPoint = "enchant_broker_free")]
        internal static extern void FreeBroker(IntPtr broker);
        [DllImport(Library, EntryPoint = "enchant_broker_request_dict")]
        internal static extern IntPtr RequestDictionary(IntPtr broker, [MarshalAs(UnmanagedType.LPUTF8Str)] string language);
        [DllImport(Library, EntryPoint = "enchant_broker_free_dict")]
        internal static extern void FreeDictionary(IntPtr broker, IntPtr dictionary);
        [DllImport(Library, EntryPoint = "enchant_dict_check")]
        internal static extern int Check(IntPtr dictionary, [MarshalAs(UnmanagedType.LPUTF8Str)] string word, nint length);
        [DllImport(Library, EntryPoint = "enchant_dict_suggest")]
        internal static extern IntPtr Suggest(IntPtr dictionary, [MarshalAs(UnmanagedType.LPUTF8Str)] string word, nint length, out nuint count);
        [DllImport(Library, EntryPoint = "enchant_dict_free_string_list")]
        internal static extern void FreeSuggestions(IntPtr dictionary, IntPtr list);
    }
}
