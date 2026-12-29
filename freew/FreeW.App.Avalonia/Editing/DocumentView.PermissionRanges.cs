using System.Globalization;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private long _permissionTypingVersion;
    private long _permissionTypingTimestamp;
    private DocPosition _permissionTypingCaret;

    private void EndPermissionTypingGroup() => _permissionTypingVersion = 0;

    // Only physical text input can join. Other callers of TryEditPermissionRange
    // retain independent history entries, including paste and selection edits.
    private bool TryInsertPermissionTyping(string? text)
    {
        var eligible = text is { Length: 1 } && !char.IsControl(text[0])
            && !char.IsSurrogate(text[0]) && NormalizedSelection() is null;
        var start = _caret;
        var before = _bus.HistoryVersion;
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var adjacent = eligible && _permissionTypingVersion != 0
            && before == _permissionTypingVersion && start.Equals(_permissionTypingCaret)
            && System.Diagnostics.Stopwatch.GetElapsedTime(_permissionTypingTimestamp, now) <= TimeSpan.FromSeconds(1);
        if (!TryEditPermissionRange(text, fromTyping: true))
        {
            EndPermissionTypingGroup();
            return false;
        }
        if (eligible && _caret.Block == start.Block && _caret.Offset == start.Offset + 1
            && _bus.HistoryVersion != before)
        {
            if (adjacent)
                MutationBus.TryJoinAppliedTyping(before, _bus.HistoryVersion, (first, last) =>
                    first is PermissionRangeTextCommand a && last is PermissionRangeTextCommand b
                        ? PermissionRangeTextCommand.TryJoinInsert(a, b, _doc) : null);
            _permissionTypingVersion = _bus.HistoryVersion;
            _permissionTypingCaret = _caret;
            _permissionTypingTimestamp = now;
        }
        else
            EndPermissionTypingGroup();
        return true;
    }

    // Supported edits stay strictly inside a single ordinary run. Replacing the run
    // at its existing index preserves run-relative permission and bookmark markers.
    // Other operations and stories retain their existing protection policy.
    private bool TryEditPermissionRange(string? text, bool? deleteBackward = null, bool selectionOnly = false, bool fromTyping = false)
    {
        if (!fromTyping)
            EndPermissionTypingGroup();
        var policy = RestrictEditingPolicy;
        if (policy.IsMarkedAsFinal || policy.Protection.Mode != ProtectionMode.ReadOnly
            || TrackChangesEnabled || _bus.IsUndoGroupOpen || text is null
            || text.Length == 0 && deleteBackward is null && !selectionOnly
            || text.Any(char.IsControl) || !IsWellFormedUtf16(text)
            || _cellCaret is not null || _nestedCaret is not null || _hfCaret is not null
            || _shapeCaret is not null || CurrentShapeTextSelection is not null
            || IsWholeBodyTableSelection || IsTableBoundaryBodySelection
            || ActiveTableDocumentEdgeSelection is not null || _pendingRunFmt is not null
            || _caret.Block < 0 || _caret.Block >= _doc.Blocks.Count)
            return false;

        // A table or another story cannot be flattened into the root paragraph sequence:
        // doing so could pair permission markers across unrelated content.
        if (_doc.Blocks.Any(block => block is not Paragraph { BlockContentControl: null }))
            return false;
        var paragraphs = _doc.Blocks.Cast<Paragraph>().ToArray();
        var paragraph = paragraphs[_caret.Block];
        if (paragraph.SpanningFieldStart is not null || paragraph.SpanningFieldOwner is not null
            || paragraph.EndsSpanningField || !paragraph.Runs.All(PermissionRangeTextCommand.IsPlainRun))
            return false;

        DocPosition startPosition, endPosition;
        if (NormalizedSelection() is { } selection)
        {
            startPosition = selection.Start;
            endPosition = selection.End;
            if (startPosition.Block != endPosition.Block)
                return false;
        }
        else
        {
            if (selectionOnly)
                return false;
            startPosition = endPosition = _caret;
            if (deleteBackward is { } backward)
            {
                var plain = paragraph.PlainText;
                if (_caret.Offset < 0 || _caret.Offset > plain.Length)
                    return false;
                if (backward)
                    startPosition = new DocPosition(_caret.Block, DocumentTextElements.Previous(plain, _caret.Offset));
                else
                    endPosition = new DocPosition(_caret.Block, DocumentTextElements.Next(plain, _caret.Offset));
            }
            else if (text.Length == 0)
                return false;
        }
        if (deleteBackward is not null || selectionOnly)
        {
            if (startPosition == endPosition || text.Length != 0)
                return false;
        }

        var planner = PermissionRangeEditPlanner.Build(paragraphs);
        if (!planner.ContainsMutation(new(startPosition.Block, startPosition.Offset),
                new(endPosition.Block, endPosition.Offset)))
            return false;

        var start = 0;
        for (var index = 0; index < paragraph.Runs.Count; index++)
        {
            var run = paragraph.Runs[index];
            var end = start + run.Text.Length;
            if (start < startPosition.Offset && endPosition.Offset < end
                && startPosition.Offset <= endPosition.Offset)
            {
                var localStart = startPosition.Offset - start;
                var localEnd = endPosition.Offset - start;
                // Exact run boundaries are ambiguous with respect to marker affinity.
                // Neither endpoint may split a Unicode text element.
                var elements = StringInfo.ParseCombiningCharacters(run.Text);
                if (Array.BinarySearch(elements, localStart) < 0 || Array.BinarySearch(elements, localEnd) < 0)
                    return false;
                var replacement = run.Text.Remove(localStart, localEnd - localStart).Insert(localStart, text);
                // Undo must also have unambiguous text-element boundaries in the resulting run.
                if (!PermissionRangeTextCommand.IsInteriorTextRange(replacement, localStart, text.Length))
                    return false;
                var block = startPosition.Block;
                _bus.EndTypingGroup();
                MutationBus.Execute(new PermissionRangeTextCommand(_doc, block, index, localStart, localEnd - localStart, text));
                _caret = new DocPosition(block, startPosition.Offset + text.Length);
                _selectionAnchor = _caret;
                return true;
            }
            start = end;
        }
        return false;
    }

    private static bool IsWellFormedUtf16(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]))
            {
                if (++i >= text.Length || !char.IsLowSurrogate(text[i]))
                    return false;
            }
            else if (char.IsLowSurrogate(text[i]))
                return false;
        }
        return true;
    }
}
