using Free.Shared.AppServices;

namespace FreeX.App.Services;

/// <summary>One explicitly selected personal-template directory. Bookmark bytes are opaque and
/// belong only in this product-owned settings file, never diagnostics or Recent workbooks.</summary>
public sealed class PersonalTemplatesLocation
{
    public int Version { get; set; } = 1;
    public string? LocalPath { get; set; }
    public string? BookmarkPayload { get; set; }

    public static bool TryCreate(string? path, string? bookmark, out PersonalTemplatesLocation? location)
    {
        location = null;
        if (string.IsNullOrWhiteSpace(bookmark) ||
            !TryNormalizePath(path, out var normalized))
            return false;
        location = new PersonalTemplatesLocation { LocalPath = normalized, BookmarkPayload = bookmark };
        return true;
    }

    public static bool TryNormalizePath(string? path, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path.Contains('\0'))
            return false;
        try
        {
            normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }
}

public sealed class PersonalTemplatesLocationStore
{
    public const string FileName = "personal-templates.json";
    private readonly JsonSettingsStore<PersonalTemplatesLocation> _store;

    public PersonalTemplatesLocationStore(string? storePath = null) =>
        _store = storePath is null
            ? JsonSettingsStore<PersonalTemplatesLocation>.ForProductFile(FileName)
            : JsonSettingsStore<PersonalTemplatesLocation>.ForPath(storePath);

    public PersonalTemplatesLocation? Load(out bool unavailable)
    {
        var saved = _store.Load();
        unavailable = _store.LastError is not null;
        if (unavailable)
            return null;
        if (saved.Version != 1)
        {
            unavailable = true;
            return null;
        }
        if (saved.LocalPath is null && saved.BookmarkPayload is null)
            return null;
        if (PersonalTemplatesLocation.TryCreate(saved.LocalPath, saved.BookmarkPayload, out var normalized))
            return normalized;
        unavailable = true;
        return null;
    }

    public bool Save(PersonalTemplatesLocation location) =>
        location.Version == 1 &&
        PersonalTemplatesLocation.TryCreate(location.LocalPath, location.BookmarkPayload, out var normalized) &&
        _store.Save(normalized!);
}
