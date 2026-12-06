using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Read-only display coordinates. Atomic fields/reference labels intentionally have no
    // fabricated raw-cache interior; their canonical Run identity remains available.
    internal sealed record ReadAloudMappedRange(Paragraph Paragraph, Run SourceRun, int SourceRunIndex,
        int DisplayStart, int DisplayLength, int? ModelRunStart, int? ModelRunLength,
        int RootBlock, int Row, int Column, int ParagraphIndex, object Occurrence);

    internal IReadOnlyList<ReadAloudMappedRange> MapReadAloudRange(
        ReadAloudUiCapture capture, int segmentIndex, SpeechProgressRange range)
    {
        if (!capture.Scope.IsCurrent) return [];
        return MapAdmittedReadAloudRange(capture, segmentIndex, range);
    }

    private IReadOnlyList<ReadAloudMappedRange> MapAdmittedReadAloudRange(
        ReadAloudUiCapture capture, int segmentIndex, SpeechProgressRange range)
    {
        if (capture.SourceMetadata is not SpeechCaptureMetadata metadata) return [];
        var slices = metadata.Slices;
        if (segmentIndex < 0
            || segmentIndex >= slices.Count || segmentIndex >= capture.Scope.Segments.Count
            || !range.IsValidFor(capture.Scope.Segments[segmentIndex].Text)) return [];
        var slice = slices[segmentIndex]; var address = slice.Location.Address;
        var mapped = new List<ReadAloudMappedRange>();
        foreach (var fragment in slice.Fragments)
        {
            var start = Math.Max(range.Start, fragment.SpokenStart);
            var end = Math.Min(range.Start + range.Length, fragment.SpokenStart + fragment.Length);
            if (end <= start) continue;
            var local = fragment.RunDisplayStart + start - fragment.SpokenStart;
            var length = end - start;
            var projection = fragment.Run.Projection;
            int? modelStart = null; int? modelLength = null;
            if (!projection.IsAtomic)
            {
                int from = -1, to = -1;
                if (projection.DisplayToModelBoundaries is { } boundaries && boundaries.Count == projection.DisplayText.Length + 1)
                { from = boundaries[local]; to = boundaries[local + length]; }
                else if (projection.DisplayText.Length == fragment.Run.RawText.Length) { from = local; to = local + length; }
                if (from >= 0 && to >= from && to <= fragment.Run.RawText.Length
                    && !SplitsDisplaySelectionSurrogate(fragment.Run.RawText, from)
                    && !SplitsDisplaySelectionSurrogate(fragment.Run.RawText, to))
                { modelStart = from; modelLength = to - from; }
            }
            mapped.Add(new(address.Model, fragment.Run.Source, projection.SourceRunIndex,
                fragment.DisplayStart + start - fragment.SpokenStart, length, modelStart, modelLength,
                address.BlockIndex, address.RowIndex, address.GridColumnIndex, address.ParagraphIndex, slice.Location));
        }
        return Array.AsReadOnly(mapped.ToArray());
    }

    private ReadAloudUiCapture? _speechHighlightCapture;
    private IReadOnlyList<ReadAloudMappedRange> _speechHighlightRanges = [];
    private static readonly IBrush SpeechHighlightBrush = new SolidColorBrush(Color.FromArgb(95, 255, 195, 40));

    // The controller brackets each subscriber with the complete captured-scope witness. Here we
    // validate only the admitted occurrence and its frozen runs, avoiding another document scan
    // for every word. The full source-currentness predicate above remains unchanged.
    internal void ShowReadAloudProgress(ReadAloudUiCapture capture, int segmentIndex, SpeechProgressRange range)
    {
        if (!Dispatcher.UIThread.CheckAccess()) return;
        var mapped = MapAdmittedReadAloudRange(capture, segmentIndex, range);
        if (mapped.Count == 0 || !SpeechPaintAdmissionCurrent(capture, mapped)) { ClearReadAloudHighlight(); return; }
        _speechHighlightCapture = capture;
        _speechHighlightRanges = mapped;
        InvalidateVisual();
    }

    internal void ClearReadAloudHighlight()
    {
        if (!Dispatcher.UIThread.CheckAccess()) return;
        if (_speechHighlightCapture is null && _speechHighlightRanges.Count == 0) return;
        _speechHighlightCapture = null; _speechHighlightRanges = []; InvalidateVisual();
    }

    private bool SpeechPaintAdmissionCurrent(ReadAloudUiCapture capture, IReadOnlyList<ReadAloudMappedRange> ranges)
    {
        if (!Dispatcher.UIThread.CheckAccess() || capture.SourceMetadata is not SpeechCaptureMetadata metadata
            || !metadata.IsContextCurrent()) return false;
        foreach (var range in ranges)
        {
            if (range.Occurrence is not SpeechLocation location || !SpeechPhysicalSlotCurrent(location)
                || !SpeechLocationCurrent(location, location.Address)
                || range.SourceRunIndex < 0 || range.SourceRunIndex >= range.Paragraph.Runs.Count
                || !ReferenceEquals(range.Paragraph.Runs[range.SourceRunIndex], range.SourceRun)) return false;
        }
        return true;
    }

    private bool SpeechPhysicalSlotCurrent(SpeechLocation location)
    {
        var a = location.Address;
        if (a.BlockIndex < 0 || a.BlockIndex >= _doc.Blocks.Count) return false;
        if (a.BodyTarget is { } body) return BodyNestedCurrent(body);
        if (a.NoteTarget is { } note)
        {
            if (!NativeNoteTargetIsCurrent(note) || note.Row < 0 || note.Row >= note.Table.Rows.Count) return false;
            return TableGridProjection.ProjectRow(note.Table.Rows[note.Row]).Any(cell => cell.StartColumn == note.Column
                && ReferenceEquals(cell.Cell, note.Cell)) && note.ParagraphIndex >= 0 && note.ParagraphIndex < note.Cell.Paragraphs.Count
                && ReferenceEquals(note.Cell.Paragraphs[note.ParagraphIndex], a.Model);
        }
        return a.RowIndex < 0 ? ReferenceEquals(_doc.Blocks[a.BlockIndex], a.Model)
            : ReferenceEquals(GetCellParagraph(a.BlockIndex, a.RowIndex, a.GridColumnIndex, a.ParagraphIndex), a.Model);
    }

    private static bool SpeechPhysicalOccurrenceMatches(SpeechLocation location, int block, int row, int column,
        int paragraph, BodyNestedParagraph? body, NativeNoteParagraph? note)
    {
        var a = location.Address;
        if (a.BlockIndex != block || a.RowIndex != row || a.GridColumnIndex != column || a.ParagraphIndex != paragraph) return false;
        if (a.BodyTarget is { } expectedBody)
            return body is not null && ReferenceEquals(expectedBody.Source, body.Source)
                && ReferenceEquals(expectedBody.Table, body.Table) && ReferenceEquals(expectedBody.Cell, body.Cell)
                && expectedBody.Ancestors.SequenceEqual(body.Ancestors);
        if (a.NoteTarget is { } expectedNote)
            return note is not null && ReferenceEquals(expectedNote.Address.Paragraph, note.Address.Paragraph)
                && ReferenceEquals(expectedNote.Table, note.Table) && ReferenceEquals(expectedNote.Cell, note.Cell);
        return body is null && note is null;
    }

    internal IReadOnlyList<Rect> ReadAloudHighlightRectangles
    {
        get
        {
            if (_speechHighlightCapture is not { } capture || !SpeechPaintAdmissionCurrent(capture, _speechHighlightRanges))
            { ClearReadAloudHighlight(); return []; }
            var rectangles = new List<Rect>();
            foreach (var range in _speechHighlightRanges)
            {
                var location = (SpeechLocation)range.Occurrence;
                var end = range.DisplayStart + range.DisplayLength;
                if (range.Row < 0)
                    foreach (var line in _bodyTextLines.Where(line => line.Block == range.RootBlock))
                    {
                        var from = Math.Max(range.DisplayStart, line.Line.FirstTextSourceIndex);
                        var to = Math.Min(end, Math.Min(line.Text.Length, line.Line.FirstTextSourceIndex + line.Line.Length));
                        if (to <= from) continue;
                        var origin = BodyTextOrigin(line);
                        foreach (var bounds in line.Line.GetTextBounds(from, to - from))
                            if (bounds.Rectangle.Width > 0) rectangles.Add(bounds.Rectangle.Translate(new Vector(origin.X, origin.Y)));
                    }
                else
                    foreach (var line in _cellLiteralLines.Where(line => SpeechPhysicalOccurrenceMatches(location,
                        line.Owner.Table, line.Owner.Row, line.Owner.Column, line.Owner.Paragraph, line.BodyTarget, line.NoteTarget)))
                    {
                        var from = Math.Max(range.DisplayStart, line.Prepared.Line.FirstTextSourceIndex);
                        var to = Math.Min(end, Math.Min(line.Plan.Text.Length, line.Prepared.Line.FirstTextSourceIndex + line.Prepared.Line.Length));
                        if (to <= from) continue;
                        var origin = CellLiteralOrigin(line);
                        foreach (var bounds in line.Prepared.Line.GetTextBounds(from, to - from))
                            if (bounds.Rectangle.Width > 0) rectangles.Add(bounds.Rectangle.Translate(new Vector(origin.X, origin.Y)));
                    }
                foreach (var pc in _placed)
                {
                    if (pc.Sentinel || pc.ShapedText is not null || pc.Ch is '\r' or '\n' or '\0'
                        || IsTextHiddenInCurrentView(pc.Fmt) || !CurrentReviewDisplayPolicy.RevisionDecision(pc.Revision).IsTextVisible
                        || !SpeechPhysicalOccurrenceMatches(location, pc.Block, pc.CellRow, pc.CellCol, pc.CellParaIdx, pc.BodyTarget, pc.NoteTarget)) continue;
                    var offset = pc.IsCell ? pc.CellParaOffset : pc.Offset;
                    if (offset >= range.DisplayStart && offset < end)
                        rectangles.Add(new Rect(pc.X, pc.Y, Math.Max(2, pc.W), pc.LineHeight));
                }
            }
            if (!SpeechPaintAdmissionCurrent(capture, _speechHighlightRanges)) { ClearReadAloudHighlight(); return []; }
            return Array.AsReadOnly(rectangles.ToArray());
        }
    }

    private void DrawReadAloudHighlight(DrawingContext context)
    {
        foreach (var rectangle in ReadAloudHighlightRectangles) context.FillRectangle(SpeechHighlightBrush, rectangle);
    }
}
