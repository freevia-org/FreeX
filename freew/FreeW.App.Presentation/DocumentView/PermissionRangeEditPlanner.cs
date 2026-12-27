using System.Globalization;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>A position in one explicitly supplied story, measured in UTF-16 paragraph text offsets.</summary>
public readonly record struct PermissionTextPosition(int ParagraphIndex, int TextOffset) : IComparable<PermissionTextPosition>
{
    public int CompareTo(PermissionTextPosition other)
    {
        var paragraph = ParagraphIndex.CompareTo(other.ParagraphIndex);
        return paragraph != 0 ? paragraph : TextOffset.CompareTo(other.TextOffset);
    }
}

/// <summary>
/// Snapshot of supported grants in one story. Rebuild after a mutation. The caller supplies the
/// story's paragraphs in document order and an authenticated editor identifier, if available.
/// </summary>
public sealed class PermissionRangeEditPlanner
{
    private static readonly string WordNamespace = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}";
    private readonly int[] _lengths;
    private readonly (PermissionTextPosition Start, PermissionTextPosition End)[] _grants;

    private PermissionRangeEditPlanner(int[] lengths, (PermissionTextPosition, PermissionTextPosition)[] grants, bool valid)
    {
        _lengths = lengths;
        _grants = grants;
        IsValid = valid;
    }

    /// <summary>False for malformed or unpaired markers. Such a story grants no exceptions.</summary>
    public bool IsValid { get; }

    public static PermissionRangeEditPlanner Build(IEnumerable<Paragraph> paragraphs, string? editor = null)
    {
        ArgumentNullException.ThrowIfNull(paragraphs);
        var story = paragraphs.ToArray();
        var lengths = story.Select(paragraph => paragraph.Runs.Sum(run => run.Text.Length)).ToArray();
        var grants = new List<(PermissionTextPosition, PermissionTextPosition)>();
        var starts = new Dictionary<long, (PermissionTextPosition Position, bool GrantsAccess)>();
        var seen = new HashSet<long>();

        PermissionRangeEditPlanner Invalid() => new(lengths, [], false);

        for (var p = 0; p < story.Length; p++)
        {
            var paragraph = story[p];
            var offsets = new int[paragraph.Runs.Count + 1];
            for (var r = 0; r < paragraph.Runs.Count; r++)
                offsets[r + 1] = offsets[r] + paragraph.Runs[r].Text.Length;

            var previousIndex = -1;
            foreach (var boundary in paragraph.PermissionBoundaries)
            {
                // A control-owned marker cannot safely delimit an unrestricted story span:
                // the other endpoint may belong to a different wrapper. Deny this story until
                // control-scoped permission ranges can be resolved explicitly.
                if (boundary.OwnerControl is not null)
                    return Invalid();
                if (boundary.RunIndex < previousIndex || boundary.RunIndex < 0 || boundary.RunIndex >= offsets.Length)
                    return Invalid();
                previousIndex = boundary.RunIndex;
                var position = new PermissionTextPosition(p, offsets[boundary.RunIndex]);
                var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (name, value) in boundary.Attributes)
                    if (!attributes.TryAdd(name, value))
                        return Invalid();
                if (!attributes.TryGetValue(WordNamespace + "id", out var rawId)
                    || !long.TryParse(rawId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                    return Invalid();

                if (boundary.Kind == BookmarkBoundaryKind.Start)
                {
                    if (!seen.Add(id))
                        return Invalid();
                    // Column restrictions, displacement, extensions, and unknown groups need a
                    // richer resolver. They never grant an unrestricted text span here.
                    var supported = attributes.Keys.All(name => name == WordNamespace + "id"
                        || name == WordNamespace + "ed" || name == WordNamespace + "edGrp");
                    var hasEditor = attributes.TryGetValue(WordNamespace + "ed", out var assignedEditor);
                    var hasGroup = attributes.TryGetValue(WordNamespace + "edGrp", out var group);
                    var matches = hasEditor && !hasGroup && !string.IsNullOrWhiteSpace(editor)
                            && string.Equals(assignedEditor, editor, StringComparison.OrdinalIgnoreCase)
                        || hasGroup && !hasEditor && string.Equals(group, "everyone", StringComparison.Ordinal);
                    starts.Add(id, (position, supported && matches));
                }
                else if (boundary.Kind == BookmarkBoundaryKind.End)
                {
                    if (!starts.Remove(id, out var start))
                        return Invalid();
                    if (start.GrantsAccess && attributes.Keys.All(name => name == WordNamespace + "id")
                        && start.Position.CompareTo(position) < 0)
                        grants.Add((start.Position, position));
                }
                else
                    return Invalid();
            }
        }

        return starts.Count == 0 ? new(lengths, grants.ToArray(), true) : Invalid();
    }

    /// <summary>
    /// Checks the entire mutation span. Insertions at an exact boundary are denied because a text
    /// offset alone cannot establish which side owns the insertion.
    /// </summary>
    public bool ContainsMutation(PermissionTextPosition start, PermissionTextPosition end)
    {
        if (!IsValid || !IsPositionValid(start) || !IsPositionValid(end) || start.CompareTo(end) > 0)
            return false;
        var insertion = start == end;
        return _grants.Any(grant => insertion
            ? grant.Start.CompareTo(start) < 0 && end.CompareTo(grant.End) < 0
            : grant.Start.CompareTo(start) <= 0 && end.CompareTo(grant.End) <= 0);
    }

    private bool IsPositionValid(PermissionTextPosition position) =>
        position.ParagraphIndex >= 0 && position.ParagraphIndex < _lengths.Length
        && position.TextOffset >= 0 && position.TextOffset <= _lengths[position.ParagraphIndex];

    /// <summary>
    /// Applies exceptions only to ordinary read-only protection. Final status and other protection
    /// modes retain their existing policy, including history, comments, and form-field restrictions.
    /// </summary>
    public bool Allows(RestrictEditingEnforcementPolicy policy, RestrictEditingOperationKind operation,
        PermissionTextPosition start, PermissionTextPosition end)
    {
        if (policy.IsMarkedAsFinal)
            return false;
        if (policy.Allows(operation))
            return true;
        return policy.Protection.Mode == ProtectionMode.ReadOnly
            && operation is RestrictEditingOperationKind.BodyTextEdit
                or RestrictEditingOperationKind.BodyTextDelete
                or RestrictEditingOperationKind.ProofingReplacement
                or RestrictEditingOperationKind.BodyFormatting
            && ContainsMutation(start, end);
    }
}
