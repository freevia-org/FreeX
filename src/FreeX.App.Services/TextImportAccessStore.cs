using Free.Shared.AppServices;

namespace FreeX.App.Services;

/// <summary>Local, user-selected macOS import grants. Bookmark payloads never enter workbooks.</summary>
public sealed class TextImportAccessStore
{
    public const string MacOsBookmarkKind = "macos-security-scoped-bookmark";
    private static readonly object Sync = new();
    private readonly JsonSettingsStore<TextImportAccessSettings> _store;

    public TextImportAccessStore(string? storePath = null) =>
        _store = storePath is null
            ? JsonSettingsStore<TextImportAccessSettings>.ForProductFile("text-import-access.json")
            : JsonSettingsStore<TextImportAccessSettings>.ForPath(storePath);

    public WorkbookFileAccessIdentity? Find(Guid? accessId, string? path)
    {
        if (accessId is null || accessId == Guid.Empty || !TryNormalize(path, out var requested))
            return null;

        lock (Sync)
        {
            var settings = _store.Load();
            if (_store.LastError is not null || settings.Version != 1 || settings.Grants is null)
                return null;

            return settings.Grants.FirstOrDefault(grant => grant?.Id == accessId &&
                IsSupported(grant.Identity) && TryNormalize(grant.Identity!.LocalPath, out var stored) &&
                PlatformPathIdentityComparer.Current.Equals(stored, requested))?.Identity;
        }
    }

    /// <summary>Remember only a bookmark obtained from an explicit file selection.</summary>
    public bool Remember(Guid accessId, WorkbookFileAccessIdentity? identity)
    {
        if (accessId == Guid.Empty || !IsSupported(identity) || !TryNormalize(identity!.LocalPath, out var path))
            return false;
        identity = identity.WithLocalPath(path);

        lock (Sync)
        {
            var settings = _store.Load();
            if (_store.LastError is not null || settings.Version != 1 || settings.Grants is null)
                return false;

            var index = settings.Grants.FindIndex(grant => grant?.Id == accessId);
            var replacement = new TextImportAccessGrant { Id = accessId, Identity = identity };
            if (index >= 0)
            {
                if (settings.Grants[index]?.Identity == identity)
                    return true;
                settings.Grants[index] = replacement;
            }
            else
                settings.Grants.Add(replacement);

            return _store.Save(settings);
        }
    }

    private static bool TryNormalize(string? path, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path.Contains('\0'))
            return false;
        try
        {
            normalized = Path.GetFullPath(path);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool IsSupported(WorkbookFileAccessIdentity? identity) =>
        identity is { HasBookmark: true, BookmarkKind: MacOsBookmarkKind };

    public sealed class TextImportAccessSettings
    {
        public int Version { get; set; } = 1;
        public List<TextImportAccessGrant> Grants { get; set; } = [];
    }

    public sealed class TextImportAccessGrant
    {
        public Guid Id { get; set; }
        public WorkbookFileAccessIdentity? Identity { get; set; }
    }
}
