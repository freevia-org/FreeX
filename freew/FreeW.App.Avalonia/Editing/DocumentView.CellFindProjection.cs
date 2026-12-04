using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private bool TryMapCellFindBoundary(int block, int row, int column, int paragraphIndex,
        int offset, bool sourceToDisplay, out int mapped)
    {
        mapped = 0;
        return GetCellParagraph(block, row, column, paragraphIndex) is { } paragraph
            && TryMapCellFindBoundary(new(paragraph, block, row, column, paragraphIndex), offset, sourceToDisplay, out mapped);
    }
    private bool TryMapCellFindBoundary(KeyboardParagraph target, int offset, bool sourceToDisplay, out int mapped)
    {
        mapped = 0;
        if (offset < 0) return false;
        var spans = BuildDisplaySelectionSpans(target);
        var sourceStart = 0; var displayStart = 0; int? candidate = null;
        foreach (var span in spans)
        {
            var sourceLength = span.SourceRun.Text.Length; var displayLength = span.DisplayText.Length;
            var start = sourceToDisplay ? sourceStart : displayStart;
            var length = sourceToDisplay ? sourceLength : displayLength;
            if (offset >= start && offset <= start + length)
            {
                var local = offset - start;
                int? converted = null;
                if (span.IsAtomic)
                {
                    // Field-cache interiors are not literal editing boundaries. Empty projected atoms
                    // with different source extents are ambiguous, so do not guess an affinity.
                    if (length == 0 && (sourceToDisplay ? displayLength : sourceLength) != 0) return false;
                    if (local == 0) converted = 0;
                    else if (local == length) converted = sourceToDisplay ? displayLength : sourceLength;
                }
                else if (span.DisplayToModelBoundaries is { } boundaries)
                {
                    if (sourceToDisplay)
                    {
                        for (var index = 0; index < boundaries.Count; index++)
                            if (boundaries[index] == local)
                            {
                                if (converted is not null) return false;
                                converted = index;
                            }
                    }
                    else if (local < boundaries.Count && boundaries[local] >= 0) converted = boundaries[local];
                }
                else if (sourceLength == displayLength) converted = local;
                if (converted is { } value)
                {
                    if (SplitsDisplaySelectionSurrogate(span.SourceRun.Text, sourceToDisplay ? local : value)
                        || SplitsDisplaySelectionSurrogate(span.DisplayText, sourceToDisplay ? value : local)) return false;
                    var point = (sourceToDisplay ? displayStart : sourceStart) + value;
                    if (candidate is { } prior && prior != point) return false;
                    candidate = point;
                }
            }
            sourceStart += sourceLength; displayStart += displayLength;
        }
        if (spans.Count == 0 && offset == 0) candidate = 0;
        if (candidate is not { } result) return false;
        mapped = result;
        return true;
    }
}
