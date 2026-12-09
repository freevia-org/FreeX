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
    private QuickPartStore _store = new();
    private string? _lastError;
    private readonly JsonSettingsStore<List<PersistedQuickPart>>? _settingsStore;

    private QuickPartLibrary(JsonSettingsStore<List<PersistedQuickPart>>? settingsStore)
    {
        _settingsStore = settingsStore is null ? null :
            JsonSettingsStore<List<PersistedQuickPart>>.ForPath(Path.GetFullPath(settingsStore.StorePath));
    }

    public IReadOnlyList<string> Names { get { lock (_sync) return _store.Names; } }
    public IReadOnlyList<QuickPart> Snippets { get { lock (_sync) return _store.Snippets; } }
    public bool IsEmpty { get { lock (_sync) return _store.Count == 0; } }
    public string? LastError { get { lock (_sync) return _lastError; } }

    public static QuickPartLibrary Load(IApplicationDataPathProvider? pathProvider = null)
    {
        try
        {
            return LoadFromStore(JsonSettingsStore<List<PersistedQuickPart>>.ForProductFile(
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
            : JsonSettingsStore<List<PersistedQuickPart>>.ForPath(path);
        return LoadFromStore(settingsStore);
    }

    private static QuickPartLibrary LoadFromStore(
        JsonSettingsStore<List<PersistedQuickPart>>? settingsStore)
    {
        var library = new QuickPartLibrary(settingsStore);
        library.TryLoad();
        return library;
    }

    public QuickPart? Get(string name) { lock (_sync) return _store.Get(name); }

    public void Save(QuickPart part) => TrySave(part);
    public void Remove(string name) => TryRemove(name);

    /// <summary>Persists one entry against the latest disk contents; failure leaves the cache unchanged.</summary>
    public bool TrySave(QuickPart part)
    {
        ArgumentNullException.ThrowIfNull(part);
        if (string.IsNullOrWhiteSpace(part.Name))
            throw new ArgumentException("A Quick Part must have a non-empty name.", nameof(part));
        return TryMutate(part, null);
    }

    /// <summary>A missing name is a successful no-op. Persistence failures are reported through LastError.</summary>
    public bool TryRemove(string name) => TryMutate(null, name);

    private void TryLoad()
    {
        if (_settingsStore is null)
            return;
        _store = ReadStore();
        _lastError = _settingsStore.LastError;
    }

    private QuickPartStore ReadStore()
    {
        var result = new QuickPartStore();
        foreach (var entry in _settingsStore!.Load())
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Name))
                continue;
            result.Add(new QuickPart(entry.Name, entry.Lines ?? [],
                entry.Gallery, entry.Category, entry.Description));
        }
        return result;
    }

    private bool TryMutate(QuickPart? part, string? removeName)
    {
        lock (ProcessSync)
        lock (_sync)
        {
            try
            {
                using var fileLock = _settingsStore is null ? null : AcquireCrossProcessLock();
                var next = _settingsStore is null ? _store : ReadStore();
                if (part is not null)
                    next.Add(part);
                else if (!next.Remove(removeName!))
                {
                    // Do not turn an unreadable file into an empty successful removal.
                    if (_settingsStore?.LastError is not null)
                        throw new IOException(_settingsStore.LastError);
                    _store = next;
                    _lastError = null;
                    return true;
                }

                if (_settingsStore is not null)
                {
                    if (_settingsStore.LastError is not null)
                        PreserveUnreadableFile();
                    if (!_settingsStore.Save(next.Snippets.Select(value => new PersistedQuickPart
                    {
                        Name = value.Name,
                        Lines = [.. value.Lines],
                        Gallery = value.Gallery,
                        Category = value.Category,
                        Description = value.Description,
                    }).ToList()))
                    {
                        _lastError = _settingsStore.LastError;
                        return false;
                    }
                }
                _store = next;
                _lastError = null;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _lastError = ex.Message;
                return false;
            }
        }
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

    private sealed class PersistedQuickPart
    {
        public PersistedQuickPart()
        {
        }

        public string Name { get; set; } = string.Empty;
        public List<string>? Lines { get; set; }
        public string? Gallery { get; set; }
        public string? Category { get; set; }
        public string? Description { get; set; }
    }
}
