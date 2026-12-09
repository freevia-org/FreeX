using System.Security.Cryptography;
using System.Text.Json;
using Free.Shared.AppServices;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.QuickParts;

/// <summary>
/// Cross-platform persistence wrapper for FreeW Quick Parts. Persistence is best-effort so an
/// unavailable or corrupt user-data store never interrupts document editing.
/// </summary>
public sealed class QuickPartLibrary
{
    private const string FileName = "quickparts.json";
    private const int CrossProcessLockTimeoutMs = 30000;
    private const int CrossProcessLockRetryDelayMs = 15;
    // A single product library is normally used; do not retain arbitrary path keys forever.
    private static readonly object ProcessSync = new();
    private readonly object _sync = new();
    private List<StoredEntry> _entries = [];
    private string? _lastError;
    private bool _unsupportedRoot;
    private readonly JsonSettingsStore<List<JsonElement>>? _settingsStore;

    private QuickPartLibrary(JsonSettingsStore<List<JsonElement>>? settingsStore)
    {
        _settingsStore = settingsStore is null ? null :
            JsonSettingsStore<List<JsonElement>>.ForPath(Path.GetFullPath(settingsStore.StorePath));
    }

    public IReadOnlyList<QuickPartLibraryEntry> Entries
    { get { lock (_sync) return Array.AsReadOnly(_entries.Select(e => e.Value)
        .OrderBy(e => e.Identity?.Name, StringComparer.OrdinalIgnoreCase)
        .ThenBy(e => e.Identity?.Gallery, StringComparer.OrdinalIgnoreCase)
        .ThenBy(e => e.Identity?.Category, StringComparer.OrdinalIgnoreCase).ToArray()); } }
    public IReadOnlyList<string> Names
    { get { lock (_sync) return _entries.Where(e => e.Value.CanInsert).Select(e => e.Value.Identity!.Name)
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray(); } }
    public IReadOnlyList<QuickPart> Snippets
    { get { lock (_sync) return _entries.Select(e => e.Value.Part).OfType<QuickPart>()
        .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray(); } }
    public bool IsEmpty { get { lock (_sync) return _entries.Count == 0; } }
    public string? LastError { get { lock (_sync) return _lastError; } }

    public static QuickPartLibrary Load(IApplicationDataPathProvider? pathProvider = null)
    {
        try
        {
            return LoadFromStore(JsonSettingsStore<List<JsonElement>>.ForProductFile(
                FileName,
                pathProvider ?? PlatformApplicationDataPathProvider.LocalInstance));
        }
        catch
        {
            return LoadFromStore(null);
        }
    }

    /// <summary>Creates a library over an explicit path; a null path creates an in-memory library.</summary>
    public static QuickPartLibrary LoadFromPath(string? path)
    {
        var settingsStore = string.IsNullOrEmpty(path)
            ? null
            : JsonSettingsStore<List<JsonElement>>.ForPath(path);
        return LoadFromStore(settingsStore);
    }

    private static QuickPartLibrary LoadFromStore(
        JsonSettingsStore<List<JsonElement>>? settingsStore)
    {
        var library = new QuickPartLibrary(settingsStore);
        library.TryLoad();
        return library;
    }

    public QuickPart? Get(string name)
    {
        lock (_sync)
        {
            var matches = ByName(_entries, name).ToArray();
            return LegacyAmbiguous(matches) ? null : matches.LastOrDefault()?.Value.Part;
        }
    }

    public QuickPartLibraryEntry? GetEntry(QuickPartIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        lock (_sync)
        {
            var matches = _entries.Where(e => identity.Matches(e.Value.Identity)).ToArray();
            return matches.FirstOrDefault(e => !e.Value.CanInsert)?.Value ?? matches.LastOrDefault()?.Value;
        }
    }

    public void Save(QuickPart part) => TrySave(part);
    public void Remove(string name) => TryRemove(name);
    public bool TrySave(QuickPart part) { ValidatePart(part); return TryMutate(part, null, null); }
    public bool TryRemove(string name) => TryMutate(null, name, null);
    public bool TrySaveEntry(QuickPart part)
    { ValidatePart(part); return TryMutate(part, null, QuickPartIdentity.Of(part)); }
    public bool TryRemoveEntry(QuickPartIdentity identity)
    { ArgumentNullException.ThrowIfNull(identity); return TryMutate(null, null, identity); }

    internal bool TryRemoveCapturedEntry(QuickPartLibraryEntry expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (expected.Identity is null) return false;
        return TryMutate(null, null, expected.Identity, expected);
    }

    private static void ValidatePart(QuickPart part)
    {
        ArgumentNullException.ThrowIfNull(part);
        if (string.IsNullOrWhiteSpace(part.Name))
            throw new ArgumentException("A Quick Part must have a non-empty name.", nameof(part));
    }

    /// <summary>Revalidates a captured library entry before picker acceptance, without writing the store.</summary>
    public bool TryResolveEntry(QuickPartLibraryEntry expected, out QuickPartLibraryEntry? current)
    {
        ArgumentNullException.ThrowIfNull(expected);
        current = null;
        lock (ProcessSync)
        lock (_sync)
        {
            try
            {
                using var fileLock = _settingsStore is null ? null : AcquireCrossProcessLock();
                var next = _settingsStore is null ? _entries : ReadEntries();
                if (_unsupportedRoot) return false;
                if (_settingsStore?.LastError is not null)
                { _lastError = _settingsStore.LastError; return false; }
                _entries = next;
                var matches = next.Where(e => expected.Identity?.Matches(e.Value.Identity) == true).ToArray();
                var found = matches.Any(e => !e.Value.CanInsert) ? null : matches.LastOrDefault()?.Value;
                _lastError = null;
                if (found is null || !found.CanInsert || found.Token != expected.Token) return false;
                current = found;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { _lastError = ex.Message; return false; }
        }
    }

    private void TryLoad()
    {
        if (_settingsStore is null) return;
        _entries = ReadEntries();
        if (!_unsupportedRoot) _lastError = _settingsStore.LastError;
    }

    private List<StoredEntry> ReadEntries()
    {
        _unsupportedRoot = false;
        try
        {
            if (File.Exists(_settingsStore!.StorePath))
            {
                using var input = File.OpenRead(_settingsStore.StorePath);
                using var json = JsonDocument.Parse(input);
                if (json.RootElement.ValueKind != JsonValueKind.Array)
                {
                    _unsupportedRoot = true;
                    _lastError = "This Quick Parts store envelope is unsupported and remains read-only.";
                    return [];
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Syntax-corrupt/unreadable files retain JsonSettingsStore's existing rescue path.
            // A syntactically valid unknown root never reaches that overwrite policy.
        }
        return _settingsStore!.Load().Select(DecodeEntry).ToList();
    }
    private static IEnumerable<StoredEntry> ByName(IEnumerable<StoredEntry> entries, string? name) =>
        entries.Where(e => string.Equals(e.Value.Identity?.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));
    private static bool LegacyAmbiguous(IReadOnlyList<StoredEntry> matches) =>
        matches.Any(e => !e.Value.CanInsert) || matches.Count > 0
        && matches.Any(e => !matches[0].Value.Identity!.Matches(e.Value.Identity));

    private bool TryMutate(QuickPart? part, string? removeName, QuickPartIdentity? exact,
        QuickPartLibraryEntry? expected = null)
    {
        lock (ProcessSync)
        lock (_sync)
        {
            try
            {
                using var fileLock = _settingsStore is null ? null : AcquireCrossProcessLock();
                var next = _settingsStore is null ? new List<StoredEntry>(_entries) : ReadEntries();
                if (_unsupportedRoot) return false;
                var matches = (exact is null ? ByName(next, part?.Name ?? removeName)
                    : next.Where(e => exact.Matches(e.Value.Identity))).ToArray();
                if (expected is not null && matches.LastOrDefault()?.Value.Token != expected.Token)
                { _lastError = "The selected building block changed or was removed."; return false; }
                if (exact is null && LegacyAmbiguous(matches) || part is not null && matches.Any(e => !e.Value.CanInsert))
                { _lastError = "The Quick Part name is ambiguous or contains unavailable content."; return false; }
                if (part is null && matches.Length == 0)
                {
                    if (_settingsStore?.LastError is not null) throw new IOException(_settingsStore.LastError);
                    _entries = next; _lastError = null; return true;
                }
                next.RemoveAll(e => matches.Contains(e));
                if (part is not null)
                {
                    var encoded = EncodeEntry(part);
                    if (!encoded.Value.CanInsert)
                    { _lastError = "The Quick Part could not be encoded without losing content."; return false; }
                    next.Add(encoded);
                }
                if (_settingsStore is not null)
                {
                    if (_settingsStore.LastError is not null) PreserveUnreadableFile();
                    if (!_settingsStore.Save(next.Select(e => e.Raw).ToList()))
                    { _lastError = _settingsStore.LastError; return false; }
                }
                _entries = next; _lastError = null; return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            { _lastError = ex.Message; return false; }
        }
    }

    private static StoredEntry EncodeEntry(QuickPart part)
    {
        var fields = new Dictionary<string, object?>
        {
            ["Name"] = part.Name, ["Lines"] = part.Lines, ["Gallery"] = part.Gallery,
            ["Category"] = part.Category, ["Description"] = part.Description,
        };
        if (part.RichContent is { } content) fields["RichContent"] = QuickPartRichJsonCodec.Encode(content);
        return DecodeEntry(JsonSerializer.SerializeToElement(fields));
    }

    private static StoredEntry DecodeEntry(JsonElement raw)
    {
        var owned = raw.Clone();
        var token = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(owned)));
        QuickPartIdentity? identity = null;
        StoredEntry Unavailable(QuickPartEntryAvailability availability) => new(owned,
            new(identity, null, availability, "This building block is unavailable.", token));
        if (owned.ValueKind != JsonValueKind.Object)
            return Unavailable(QuickPartEntryAvailability.Invalid);
        try
        {
            string? Text(string name) => owned.TryGetProperty(name, out var value)
                ? value.ValueKind == JsonValueKind.Null ? null : value.GetString() : null;
            var name = Text("Name");
            if (string.IsNullOrWhiteSpace(name)) return Unavailable(QuickPartEntryAvailability.Invalid);
            identity = new(name, Text("Gallery"), Text("Category"));
            if (!QuickPartRichJsonCodec.UniqueProperties(owned)) return Unavailable(QuickPartEntryAvailability.Invalid);
            var description = Text("Description");
            QuickPart part;
            var richFields = owned.EnumerateObject().Where(p =>
                string.Equals(p.Name, "RichContent", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (richFields.Length != 0)
            {
                if (richFields.Length != 1 || richFields[0].Name != "RichContent")
                    return Unavailable(QuickPartEntryAvailability.Invalid);
                if (!QuickPartRichJsonCodec.TryDecode(richFields[0].Value, out var content, out var availability))
                    return Unavailable(availability);
                part = QuickPart.FromRichContent(identity.Name, content!, identity.Gallery, identity.Category, description);
            }
            else
            {
                var lines = owned.TryGetProperty("Lines", out var values) && values.ValueKind != JsonValueKind.Null
                    ? values.EnumerateArray().Select(v => v.GetString() ?? string.Empty).ToArray() : [];
                part = new(identity.Name, lines, identity.Gallery, identity.Category, description);
            }
            return new(owned, new(identity, part, part.RichContent is null ? QuickPartEntryAvailability.PlainText
                : QuickPartEntryAvailability.RichFragment, null, token));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        { return Unavailable(QuickPartEntryAvailability.Invalid); }
    }

    private void PreserveUnreadableFile()
    {
        // Keep JsonSettingsStore's first-rescue policy, but never overwrite an unreadable
        // library if its best-effort quarantine cannot preserve those original bytes.
        var path = _settingsStore!.StorePath;
        if (!File.Exists(path))
            throw new IOException(_settingsStore.LastError);
        var backup = path + ".unreadable";
        if (File.Exists(backup))
        {
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(File.ReadAllBytes(backup)))
                throw new IOException("The existing Quick Parts rescue contains different bytes; the current unreadable file was preserved.");
        }
        else
            File.Copy(path, backup, overwrite: false);
    }

    private IDisposable AcquireCrossProcessLock()
    {
        var path = _settingsStore!.StorePath + ".lock";
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var deadline = Environment.TickCount64 + CrossProcessLockTimeoutMs;
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (Environment.TickCount64 < deadline)
            {
                Thread.Sleep(CrossProcessLockRetryDelayMs);
            }
            catch (IOException ex)
            {
                throw new IOException($"Timed out acquiring the Quick Parts lock '{path}'.", ex);
            }
        }
    }

    private sealed record StoredEntry(JsonElement Raw, QuickPartLibraryEntry Value);
}
