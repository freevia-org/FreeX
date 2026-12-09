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
    private readonly IReadOnlyList<QuickPartLibraryEntry> _entries;
    private readonly IReadOnlyList<string> _names;
    private readonly bool _supportsRichContent;

    public QuickPartInsertSession(QuickPartLibrary library, bool supportsRichContent = false)
    {
        ArgumentNullException.ThrowIfNull(library);
        _library = library;
        _supportsRichContent = supportsRichContent;
        _entries = library.Entries;
        _names = Array.AsReadOnly(_entries.Select(e => e.Identity is not { } id ? "Unavailable building block"
            : _entries.Count(other => string.Equals(other.Identity?.Name, id.Name, StringComparison.OrdinalIgnoreCase)) > 1
                ? $"{id.Name} ({id.Gallery} / {id.Category})" : id.Name).ToArray());
        Current = BuildState(_entries.Count == 0 ? -1 : 0);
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
        if (!_library.TryResolveEntry(captured, out var current) || current?.Part is not { } part
            || part.RichContent is not null && !_supportsRichContent)
            return null;
        return new QuickPartInsertAction(part.Name, part.Text)
        { RichContent = part.RichContent, Identity = part.RichContent is null ? null : current.Identity };
    }

    private QuickPartInsertState BuildState(int selectedIndex)
    {
        // Selection indexes belong to the displayed constructor snapshot, never a later library list.
        var normalizedIndex = _names.Count == 0 ? -1 : Math.Clamp(selectedIndex, 0, _names.Count - 1);
        var available = normalizedIndex >= 0 && _entries[normalizedIndex].CanInsert
            && (_supportsRichContent || _entries[normalizedIndex].Part!.RichContent is null);
        return new QuickPartInsertState(_names, normalizedIndex) { SelectedEntryAvailable = available };
    }
}
