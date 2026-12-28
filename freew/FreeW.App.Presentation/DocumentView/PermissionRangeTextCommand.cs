using System.Globalization;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>
/// A single-run edit with immutable witnesses for the root story and permission markers.
/// History exceptions are available only while the exact expected state and grant remain valid.
/// </summary>
public sealed class PermissionRangeTextCommand : IDocumentCommand
{
    private sealed record RunState(Run Run, string Text, RunFormatting Formatting, string? StyleId)
    {
        public static RunState Capture(Run run) => new(run, run.Text, run.Formatting, run.StyleId);
        public bool Matches(Run run) => ReferenceEquals(Run, run) && Text == run.Text
            && Formatting == run.Formatting && StyleId == run.StyleId && IsPlainRun(run);
    }

    private sealed record MarkerState(PermissionBoundary Boundary, BookmarkBoundaryKind Kind, int RunIndex,
        KeyValuePair<string, string>[] Attributes, ContentControl? Owner)
    {
        public static MarkerState Capture(PermissionBoundary boundary) =>
            new(boundary, boundary.Kind, boundary.RunIndex, [.. boundary.Attributes], boundary.OwnerControl);

        public bool Matches(PermissionBoundary boundary) => ReferenceEquals(Boundary, boundary) && Kind == boundary.Kind
            && RunIndex == boundary.RunIndex && ReferenceEquals(Owner, boundary.OwnerControl)
            && Attributes.SequenceEqual(boundary.Attributes);
    }

    private readonly TextDocument _document;
    private readonly ProtectionSettings _protection;
    private readonly Paragraph[] _story;
    private readonly MarkerState[][] _markers;
    private readonly BookmarkBoundary[] _bookmarks;
    private readonly RunState[] _before, _after;
    private readonly int _block, _runIndex, _offset, _removedLength, _insertedLength;

    public PermissionRangeTextCommand(TextDocument document, int block, int runIndex,
        int offset, int removedLength, string inserted)
    {
        _document = document;
        _protection = document.Protection;
        _story = document.Blocks.Cast<Paragraph>().ToArray();
        _markers = _story.Select(p => p.PermissionBoundaries.Select(MarkerState.Capture).ToArray()).ToArray();
        _block = block;
        _runIndex = runIndex;
        _offset = offset;
        _removedLength = removedLength;
        _insertedLength = inserted.Length;
        var paragraph = _story[block];
        _bookmarks = [.. paragraph.BookmarkBoundaries];
        _before = paragraph.Runs.Select(RunState.Capture).ToArray();
        var run = paragraph.Runs[runIndex];
        var replacement = RevisionEditPlanner.CloneRunWithText(run,
            run.Text.Remove(offset, removedLength).Insert(offset, inserted));
        _after = [.. _before];
        _after[runIndex] = RunState.Capture(replacement);
    }

    private PermissionRangeTextCommand(PermissionRangeTextCommand first, PermissionRangeTextCommand last)
    {
        _document = first._document;
        _protection = first._protection;
        _story = first._story;
        _markers = first._markers;
        _bookmarks = first._bookmarks;
        _before = first._before;
        _after = last._after;
        _block = first._block;
        _runIndex = first._runIndex;
        _offset = first._offset;
        _removedLength = 0;
        _insertedLength = first._insertedLength + last._insertedLength;
    }

    /// <summary>
    /// Joins two already-applied adjacent insertions as one single-run command.
    /// No child commands are replayed or admitted to protected history.
    /// </summary>
    public static PermissionRangeTextCommand? TryJoinInsert(
        PermissionRangeTextCommand first, PermissionRangeTextCommand last, TextDocument document)
    {
        if (first._removedLength != 0 || last._removedLength != 0
            || first._insertedLength == 0 || last._insertedLength == 0
            || first._insertedLength + last._insertedLength > 128
            || !last.CanUndo(document)
            || !ReferenceEquals(first._document, last._document)
            || first._protection != last._protection || first._block != last._block
            || first._runIndex != last._runIndex || first._offset + first._insertedLength != last._offset
            || first._story.Length != last._story.Length
            || !first._before.All(s => IsPlainRun(s.Run))
            || !first._after.SequenceEqual(last._before)
            || !first._bookmarks.SequenceEqual(last._bookmarks))
            return null;
        for (var i = 0; i < first._story.Length; i++)
        {
            if (!ReferenceEquals(first._story[i], last._story[i])
                || first._markers[i].Length != last._markers[i].Length)
                return null;
            for (var j = 0; j < first._markers[i].Length; j++)
            {
                var boundary = first._story[i].PermissionBoundaries[j];
                if (!first._markers[i][j].Matches(boundary) || !last._markers[i][j].Matches(boundary))
                    return null;
            }
        }
        var joined = new PermissionRangeTextCommand(first, last);
        return joined.CanUndo(document) ? joined : null;
    }

    public string Label => "Edit permitted text";

    /// <summary>Checks an undo against the current protected document without mutating it.</summary>
    public bool CanUndo(TextDocument document) => CanHistory(document, undo: true);

    /// <summary>Checks a redo against the current protected document without mutating it.</summary>
    public bool CanRedo(TextDocument document) => CanHistory(document, undo: false);

    private bool CanHistory(TextDocument document, bool undo)
    {
        if (document.MarkedAsFinal || document.TrackRevisions
            || !Matches(document, undo ? _after : _before))
            return false;

        // Once protection is genuinely removed, ordinary history policy permits
        // this edit. Keep the same exact-state witnesses before touching the run.
        if (document.Protection.Mode == ProtectionMode.None)
            return true;
        if (document.Protection.Mode != ProtectionMode.ReadOnly || document.Protection != _protection)
            return false;

        var paragraph = _story[_block];
        var run = paragraph.Runs[_runIndex];
        var length = undo ? _insertedLength : _removedLength;
        if (!IsInteriorTextRange(run.Text, _offset, length))
            return false;
        var start = paragraph.Runs.Take(_runIndex).Sum(r => r.Text.Length) + _offset;
        var planner = PermissionRangeEditPlanner.Build(_story);
        return planner.ContainsMutation(new(_block, start), new(_block, start + length));
    }

    private bool Matches(TextDocument document, RunState[] expected)
    {
        if (!ReferenceEquals(document, _document) || document.Blocks.Count != _story.Length)
            return false;
        for (var i = 0; i < _story.Length; i++)
        {
            if (!ReferenceEquals(document.Blocks[i], _story[i]) || _story[i].BlockContentControl is not null
                || _story[i].PermissionBoundaries.Count != _markers[i].Length)
                return false;
            for (var j = 0; j < _markers[i].Length; j++)
                if (!_markers[i][j].Matches(_story[i].PermissionBoundaries[j]))
                    return false;
        }
        var paragraph = _story[_block];
        if (paragraph.SpanningFieldStart is not null || paragraph.SpanningFieldOwner is not null
            || paragraph.EndsSpanningField || !paragraph.BookmarkBoundaries.SequenceEqual(_bookmarks)
            || paragraph.Runs.Count != expected.Length)
            return false;
        for (var i = 0; i < expected.Length; i++)
            if (!expected[i].Matches(paragraph.Runs[i]))
                return false;
        return true;
    }

    public void Apply(IDocumentCommandContext context)
    {
        if (!Matches(context.Document, _before))
            throw new InvalidOperationException("The permission edit target has changed.");
        _story[_block].Runs[_runIndex] = _after[_runIndex].Run;
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (!Matches(context.Document, _after))
            throw new InvalidOperationException("The permission edit target has changed.");
        _story[_block].Runs[_runIndex] = _before[_runIndex].Run;
    }

    public static bool IsInteriorTextRange(string text, int start, int length)
    {
        if (start <= 0 || length < 0 || start > text.Length - length || start + length >= text.Length)
            return false;
        var elements = StringInfo.ParseCombiningCharacters(text);
        return Array.BinarySearch(elements, start) >= 0 && Array.BinarySearch(elements, start + length) >= 0;
    }

    public static bool IsPlainRun(Run run) =>
        !RevisionEditPlanner.RunCarriesNonTextContent(run)
        && run.PositionalTab is null && run.Citation is null
        && run.FootnoteId is null && run.EndnoteId is null && !run.IsCommentReference
        && !run.IsPageBreak && !run.IsColumnBreak && run.Revision == RevisionKind.None
        && run.FormatRevision is null && run.NestedRevision is null && run.MoveRevisionId is null
        && run.CommentId is null && run.InlineCustomXml is null && run.SmartTag is null
        && run.BidiScope is null && run.BidiOriginalRtl is null && !run.Formatting.Hidden
        && run.HyperlinkUrl is null && run.HyperlinkAnchor is null;
}
