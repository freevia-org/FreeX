using FreeW.Core.Model;

namespace FreeW.App.Presentation.QuickParts;

/// <summary>Shared Building Blocks Organizer display, sizing, and selection-state contract.</summary>
public static class BuildingBlocksOrganizerPlanner
{
    public const string Title = "Building Blocks Organizer";
    public const string InsertText = "Insert";
    public const string DeleteText = "Delete";
    public const string CloseText = "Close";
    public const double Width = 660;
    public const double ListMinWidth = 300;
    public const double ListMinHeight = 240;
    public const double PreviewMinWidth = 300;
    public const double PreviewMinHeight = 240;
    public const double ColumnGap = 12;
    public const string ListLabel = "Building blocks:";
    public const string PreviewLabel = "Preview:";
    public const string EmptyStatus = "No building blocks saved yet. Select some text and choose Save Selection to Quick Parts first.";
    public const string NoFilterMatchesStatus = "No building blocks match the filter.";

    public static string FormatListItem(QuickPart part)
    {
        ArgumentNullException.ThrowIfNull(part);
        return $"{part.Name}  ({part.Gallery} / {part.Category})";
    }

    public static string FormatPreview(QuickPart? part) =>
        part is null
            ? string.Empty
            : string.IsNullOrEmpty(part.Description)
                ? part.Text
                : $"{part.Description}\n\n{part.Text}";

    public static string FormatRemovedStatus(string name) =>
        $"Removed \"{name}\".";

    public static BuildingBlocksOrganizerSession CreateSession(QuickPartLibrary library, bool supportsRichContent = false) =>
        new(library, supportsRichContent);
}

/// <summary>A host-neutral list item retaining the full Quick Part metadata for selection.</summary>
public sealed record BuildingBlockListItem(QuickPart Part)
{
    public QuickPartLibraryEntry? Entry { get; init; }
    public override string ToString() => BuildingBlocksOrganizerPlanner.FormatListItem(Part);
}

public enum BuildingBlocksOrganizerActionKind
{
    Insert,
}

public sealed record BuildingBlocksOrganizerAction(
    BuildingBlocksOrganizerActionKind Kind,
    string Name,
    string Text)
{
    public QuickPartRichContent? RichContent { get; init; }
    public QuickPartIdentity? Identity { get; init; }
}

public sealed record BuildingBlocksOrganizerState(
    IReadOnlyList<BuildingBlockListItem> Items,
    int SelectedIndex,
    string PreviewText,
    string StatusText,
    bool CanInsert,
    bool CanDelete)
{
    public BuildingBlockListItem? SelectedItem =>
        SelectedIndex >= 0 && SelectedIndex < Items.Count
            ? Items[SelectedIndex]
            : null;
}

/// <summary>
/// Owns organizer filtering, selection, preview, command enablement, deletion, and acceptance.
/// Renderers only project <see cref="Current"/> into their native controls.
/// </summary>
public sealed class BuildingBlocksOrganizerSession
{
    private readonly QuickPartLibrary _library;
    private string _filter = string.Empty;
    private readonly bool _supportsRichContent;

    public BuildingBlocksOrganizerSession(QuickPartLibrary library, bool supportsRichContent = false)
    {
        ArgumentNullException.ThrowIfNull(library);
        _library = library;
        _supportsRichContent = supportsRichContent;
        Current = BuildState(selectedIdentity: null, statusText: null);
    }

    public BuildingBlocksOrganizerState Current { get; private set; }

    public BuildingBlocksOrganizerState SetFilter(string? filter)
    {
        var selectedIdentity = Current.SelectedItem?.Entry?.Identity;
        _filter = filter?.Trim() ?? string.Empty;
        Current = BuildState(selectedIdentity, statusText: null);
        return Current;
    }

    public BuildingBlocksOrganizerState SelectIndex(int selectedIndex)
    {
        var normalizedIndex = selectedIndex >= 0 && selectedIndex < Current.Items.Count
            ? selectedIndex
            : -1;
        var selected = normalizedIndex >= 0 ? Current.Items[normalizedIndex] : null;
        Current = Current with
        {
            SelectedIndex = normalizedIndex,
            PreviewText = BuildingBlocksOrganizerPlanner.FormatPreview(selected?.Part),
            CanInsert = CanInsertEntry(selected?.Entry),
            CanDelete = selected?.Entry?.Identity is not null,
        };
        return Current;
    }

    public BuildingBlocksOrganizerAction? AcceptSelection()
    {
        var expected = Current.SelectedItem?.Entry;
        if (!Current.CanInsert || expected is null || !_library.TryResolveEntry(expected, out var current)
            || current?.Part is not { } part || !CanInsertEntry(current))
            return null;
        return new BuildingBlocksOrganizerAction(BuildingBlocksOrganizerActionKind.Insert, part.Name, part.Text)
        { RichContent = part.RichContent, Identity = part.RichContent is null ? null : current.Identity };
    }

    public BuildingBlocksOrganizerState DeleteSelection()
    {
        var expected = Current.SelectedItem?.Entry;
        var identity = expected?.Identity;
        if (identity is null) return Current;
        var removed = _library.TryRemoveCapturedEntry(expected!);
        Current = BuildState(identity, removed
            ? BuildingBlocksOrganizerPlanner.FormatRemovedStatus(identity.Name) : _library.LastError);
        return Current;
    }

    private BuildingBlocksOrganizerState BuildState(QuickPartIdentity? selectedIdentity, string? statusText)
    {
        var items = _library.Entries.Select(entry => new BuildingBlockListItem(entry.Part ??
                new QuickPart(entry.Identity?.Name ?? "Unavailable building block", [],
                    entry.Identity?.Gallery, entry.Identity?.Category, entry.Error)) { Entry = entry })
            .Where(item => MatchesFilter(item.Part)).ToArray();
        var selectedIndex = FindSelectedIndex(items, selectedIdentity);
        var selected = selectedIndex >= 0 ? items[selectedIndex] : null;
        var emptyStatus = _library.IsEmpty
            ? BuildingBlocksOrganizerPlanner.EmptyStatus
            : items.Length == 0
                ? BuildingBlocksOrganizerPlanner.NoFilterMatchesStatus
                : string.Empty;

        return new BuildingBlocksOrganizerState(
            items,
            selectedIndex,
            BuildingBlocksOrganizerPlanner.FormatPreview(selected?.Part),
            statusText ?? emptyStatus,
            CanInsert: CanInsertEntry(selected?.Entry),
            CanDelete: selected?.Entry?.Identity is not null);
    }

    private bool CanInsertEntry(QuickPartLibraryEntry? entry) => entry?.CanInsert == true
        && (_supportsRichContent || entry.Part!.RichContent is null);

    private bool MatchesFilter(QuickPart part)
    {
        if (_filter.Length == 0)
            return true;

        return Contains(part.Name) ||
            Contains(part.Gallery) ||
            Contains(part.Category) ||
            Contains(part.Description) ||
            Contains(part.Text);
    }

    private bool Contains(string value) =>
        value.Contains(_filter, StringComparison.OrdinalIgnoreCase);

    private static int FindSelectedIndex(
        IReadOnlyList<BuildingBlockListItem> items,
        QuickPartIdentity? selectedIdentity)
    {
        if (selectedIdentity is not null)
        {
            for (var index = 0; index < items.Count; index++)
            {
                if (selectedIdentity.Matches(items[index].Entry?.Identity))
                {
                    return index;
                }
            }
        }

        return items.Count == 0 ? -1 : 0;
    }
}
