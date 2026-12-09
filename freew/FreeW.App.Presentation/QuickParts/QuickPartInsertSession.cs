using FreeW.Core.Model;

namespace FreeW.App.Presentation.QuickParts;

public sealed record QuickPartInsertState(
    IReadOnlyList<string> Names,
    int SelectedIndex)
{
    public bool IsEmpty => Names.Count == 0;
    public bool SelectedEntryAvailable { get; init; } = true;
    public bool CanInsert => SelectedEntryAvailable && SelectedIndex >= 0 && SelectedIndex < Names.Count;
}

public sealed record QuickPartInsertAction(string Name, string Text)
{
    public QuickPartRichContent? RichContent { get; init; }
    public QuickPartIdentity? Identity { get; init; }
}

/// <summary>
/// Owns saved Quick Part selection and acceptance for both renderers. Native dialogs only project
/// <see cref="Current"/> and report selection changes.
/// </summary>
public sealed class QuickPartInsertSession
{
    private readonly QuickPartLibrary _library;
    private IReadOnlyList<QuickPartLibraryEntry> _entries = [];

    public QuickPartInsertSession(QuickPartLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);
        _library = library;
        Current = BuildState(library.IsEmpty ? -1 : 0);
    }

    public QuickPartInsertState Current { get; private set; }

    public QuickPartInsertState SelectIndex(int selectedIndex)
    {
        Current = BuildState(selectedIndex);
        return Current;
    }

    public QuickPartInsertAction? AcceptSelection()
    {
        if (!Current.CanInsert)
            return null;

        var captured = _entries[Current.SelectedIndex];
        if (!_library.TryResolveEntry(captured, out var current) || current?.Part is not { } part)
            return null;
        return new QuickPartInsertAction(part.Name, part.Text)
        { RichContent = part.RichContent, Identity = part.RichContent is null ? null : current.Identity };
    }

    private QuickPartInsertState BuildState(int selectedIndex)
    {
        _entries = _library.Entries;
        var names = _entries.Select(e => e.Identity is not { } id ? "Unavailable building block"
            : _entries.Count(other => string.Equals(other.Identity?.Name, id.Name, StringComparison.OrdinalIgnoreCase)) > 1
                ? $"{id.Name} ({id.Gallery} / {id.Category})" : id.Name).ToArray();
        var normalizedIndex = names.Length == 0
            ? -1
            : Math.Clamp(selectedIndex, 0, names.Length - 1);
        return new QuickPartInsertState(names, normalizedIndex)
        { SelectedEntryAvailable = normalizedIndex >= 0 && _entries[normalizedIndex].CanInsert };
    }
}
