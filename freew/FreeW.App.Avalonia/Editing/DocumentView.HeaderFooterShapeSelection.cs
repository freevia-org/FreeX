using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Read-only source ranges do not grant clipboard serialization or formatting authority.
    // They describe the selected canonical textbox paragraphs, never the dormant BODY caret.
    private IReadOnlyList<DocumentFormattingTextRange> HeaderFooterShapeSelectionFormattingRanges()
    {
        if (!HeaderFooterShapeRange(out var start, out var end)
            || start.ParagraphIndex == end.ParagraphIndex && start.Offset == end.Offset)
            return Array.Empty<DocumentFormattingTextRange>();

        var ranges = new List<DocumentFormattingTextRange>();
        AddFormattingRanges(ranges, start.Target.Shape.TextParagraphs,
            start.ParagraphIndex, start.Offset, end.ParagraphIndex, end.Offset);
        return ranges.AsReadOnly();
    }
}
