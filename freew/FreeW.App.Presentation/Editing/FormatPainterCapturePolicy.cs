using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

/// <summary>Capture intent for ordinary BODY text; null clipboard values still mean defaults.</summary>
public static class FormatPainterCapturePolicy
{
    public static bool IncludeParagraphFormatting(TextDocument document, DocumentTextRange? selection)
    {
        ArgumentNullException.ThrowIfNull(document);
        // Preserve the established caret and unsupported/tracked/protected capture contracts.
        if (document.TrackRevisions || document.MarkedAsFinal || document.Protection.Mode != ProtectionMode.None
            || selection is not { IsCollapsed: false } value) return true;
        var range = value.Normalize();
        // A BODY block boundary owns a paragraph mark. Partial cross-paragraph captures retain
        // their existing behavior; this slice changes only a character-only ordinary source.
        if (range.Start.BlockIndex != range.End.BlockIndex
            || range.Start.BlockIndex < 0 || range.Start.BlockIndex >= document.Blocks.Count
            || document.Blocks[range.Start.BlockIndex] is not Paragraph paragraph
            || range.Start.Offset < 0 || range.End.Offset > paragraph.PlainText.Length
            || paragraph.BlockContentControl is not null || paragraph.BlockCustomXml is not null
            || paragraph.ParagraphFormatRevision is not null || paragraph.MarkRevision != RevisionKind.None
            || paragraph.MarkRevisionAuthor is not null || paragraph.MarkRevisionDateXml is not null
            || paragraph.SpanningFieldStart is not null || paragraph.SpanningFieldOwner is not null || paragraph.EndsSpanningField
            || paragraph.Runs.Any(run => StoryParagraphRunEditPlanner.IsAtomic(run) || run.Control is not null
                || run.Revision != RevisionKind.None || run.FormatRevision is not null
                || run.RevisionAuthor is not null || run.RevisionDateXml is not null
                || run.NestedRevision is not null || run.MoveRevisionId is not null
                || run.CommentId is not null || run.HyperlinkUrl is not null || run.HyperlinkAnchor is not null
                || run.HyperlinkTooltip is not null)) return true;
        return false;
    }
}
