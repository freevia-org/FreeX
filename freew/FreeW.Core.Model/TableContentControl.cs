namespace FreeW.Core.Model;

/// <summary>
/// The identity of one structural content-control envelope around adjacent table rows or cells.
/// Its typed properties are preservation data; this model neither evaluates binding/date values nor
/// places control marks on the contained runs. Date, plain-text, rich-text and group metadata are
/// supported; this is a single envelope, without nested same-level structural wrappers.
/// IO and editor capability remains separate.
/// </summary>
public sealed class TableContentControl
{
    public TableContentControl(ContentControl properties)
    {
        ArgumentNullException.ThrowIfNull(properties);
        if (properties.Kind is not (ContentControlKind.DatePicker or ContentControlKind.PlainText
            or ContentControlKind.RichText or ContentControlKind.Group))
            throw new ArgumentException("This structural content-control kind is not supported.", nameof(properties));
        Properties = properties.ListItems is null ? properties
            : properties with { ListItems = Array.AsReadOnly(properties.ListItems.ToArray()) };
    }

    public ContentControl Properties { get; }
}

// Structural wrappers are contiguous sibling groups, never implicit per-node formatting.
internal static class TableContentControlGroups
{
    internal static void Validate<T>(IReadOnlyList<T> nodes, Func<T, TableContentControl?> control,
        object owner, Dictionary<object, object> owners, string path) where T : class
    {
        var completed = new HashSet<TableContentControl>(ReferenceEqualityComparer.Instance);
        TableContentControl? previous = null;
        for (var index = 0; index < nodes.Count; index++)
        {
            var node = nodes[index];
            if (node is null) throw new HeaderFooterIntegrityException("NullNode", "A table container contains a null member.", $"{path}/{index}", "non-null node", null, owner);
            var current = control(node);
            if (!ReferenceEquals(previous, current))
            {
                if (previous is not null) completed.Add(previous);
                if (current is not null && completed.Contains(current))
                    throw new HeaderFooterIntegrityException("ControlBoundary", "A table control group must be contiguous.", $"{path}/{index}/control", "contiguous group", current, owner);
                previous = current;
            }
            if (current is null) continue;
            if (owners.TryGetValue(current, out var prior) && !ReferenceEquals(prior, owner))
                throw new HeaderFooterIntegrityException("ControlOwnership", "A table control cannot span distinct containers.", $"{path}/{index}/control", prior, owner, node);
            owners[current] = owner;
        }
    }

    internal static void ValidateRange<T>(IReadOnlyList<T> nodes, Func<T, TableContentControl?> control,
        int start, int count, object owner) where T : class
    {
        HeaderFooter.ValidateRange(start, count, nodes.Count);
        var end = start + count;
        var startsInsideGroup = start > 0 && start < nodes.Count && control(nodes[start]) is { } first
            && ReferenceEquals(first, control(nodes[start - 1]));
        var endsInsideGroup = end > 0 && end < nodes.Count && control(nodes[end]) is { } last
            && ReferenceEquals(last, control(nodes[end - 1]));
        if (startsInsideGroup || endsInsideGroup)
            throw new HeaderFooterIntegrityException("ControlBoundary", "Structural edits must cover complete table control groups or use group boundaries.", "table/controlGroup", "whole group or boundary", $"{start}:{count}", owner);
    }
}
