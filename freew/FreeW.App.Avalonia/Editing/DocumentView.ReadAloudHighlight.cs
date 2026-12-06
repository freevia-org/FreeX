using Avalonia;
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
        if (capture.SourceMetadata is not IReadOnlyList<SpeechSlice> slices || segmentIndex < 0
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

    // Painting remains pending an actual end-to-end RED at the verified progress-delivery boundary.
    internal IReadOnlyList<Rect> ReadAloudHighlightRectangles => [];
}
