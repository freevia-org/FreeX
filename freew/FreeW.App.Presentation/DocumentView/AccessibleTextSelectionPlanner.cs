using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>A directed selection in authored body text (UTF-16 offsets, excluding list markers).</summary>
public sealed record AccessibleBodyTextSelection(int BlockIndex, int Anchor, int Focus)
{
    public int Start => Math.Min(Anchor, Focus);
    public int End => Math.Max(Anchor, Focus);
    public int Length => End - Start;
}

/// <summary>
/// Maps semantic text elements to real editor selections. SelectionItem providers may select
/// paragraphs or runs, but cannot create discontiguous text selections in the editor.
/// Other stories and nested tables require their own addresses and are not body ranges.
/// </summary>
public static class AccessibleTextSelectionPlanner
{
    public static AccessibleBodyTextSelection? ForNode(TextDocument document, DocumentAccessibilityNode node)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind is not (DocumentAccessibilityNodeKind.Paragraph
                or DocumentAccessibilityNodeKind.Heading or DocumentAccessibilityNodeKind.TextRun)
            || node.StoryKind != DocumentAccessibilityStoryKind.Body || node.RowIndex >= 0
            || node.TablePath is { Count: > 0 } || node.IsFloatingObject
            || node.BlockIndex < 0 || node.BlockIndex >= document.Blocks.Count
            || document.Blocks[node.BlockIndex] is not Paragraph paragraph)
            return null;

        var text = paragraph.PlainText;
        if (node.Kind is DocumentAccessibilityNodeKind.Paragraph or DocumentAccessibilityNodeKind.Heading)
            return new AccessibleBodyTextSelection(node.BlockIndex, 0, text.Length);

        if (node.Kind != DocumentAccessibilityNodeKind.TextRun
            || node.TextStart < 0 || node.TextLength <= 0
            || node.TextStart > text.Length - node.TextLength
            || !text.AsSpan(node.TextStart, node.TextLength).SequenceEqual(node.Value.AsSpan()))
            return null;

        return new AccessibleBodyTextSelection(node.BlockIndex, node.TextStart, node.TextStart + node.TextLength);
    }

    public static bool IsSameRange(AccessibleBodyTextSelection? current, AccessibleBodyTextSelection target) =>
        current is not null && current.Length > 0 && current.BlockIndex == target.BlockIndex
        && current.Start == target.Start && current.End == target.End;

    /// <summary>Extends only touching or overlapping ranges in the same paragraph.</summary>
    public static AccessibleBodyTextSelection? Add(
        AccessibleBodyTextSelection? current, AccessibleBodyTextSelection target)
    {
        if (current is null || current.Length == 0)
            return target;
        if (current.BlockIndex != target.BlockIndex || target.Start > current.End || target.End < current.Start)
            return null;
        var start = Math.Min(current.Start, target.Start);
        var end = Math.Max(current.End, target.End);
        return current.Focus < current.Anchor
            ? new AccessibleBodyTextSelection(current.BlockIndex, end, start)
            : new AccessibleBodyTextSelection(current.BlockIndex, start, end);
    }
}
