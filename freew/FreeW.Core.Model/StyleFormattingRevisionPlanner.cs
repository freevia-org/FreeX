namespace FreeW.Core.Model;

/// <summary>Preserves the original style link alongside formatting when recording tracked edits.</summary>
public static class StyleFormattingRevisionPlanner
{
    public static void TrackRunChange(Run source, Run result, TextDocument? document, string? author, string? date,
        bool forceTracking = false)
    {
        if (document is null || document.DoNotTrackFormatting || (!document.TrackRevisions && !forceTracking))
            return;
        var styleChanged = source.StyleId != result.StyleId;
        if (!styleChanged && source.Formatting == result.Formatting)
            return;
        var revision = result.FormatRevision ?? new FormatRevision(source.Formatting,
            string.IsNullOrWhiteSpace(author) ? "FreeW User" : author.Trim(), date);
        if (styleChanged && !revision.HasPreviousStyleId)
            revision = revision with { HasPreviousStyleId = true, PreviousStyleId = source.StyleId };
        result.FormatRevision = revision;
    }

    public static void ApplyParagraphStyle(Paragraph paragraph, string? styleId, TextDocument document,
        string? author, string? date)
    {
        if (paragraph.StyleId == styleId) return;
        if (document is { TrackRevisions: true, DoNotTrackFormatting: false })
        {
            var revision = paragraph.ParagraphFormatRevision ?? new ParagraphFormatRevision(paragraph.Formatting,
                string.IsNullOrWhiteSpace(author) ? "FreeW User" : author.Trim(), date);
            if (!revision.HasPreviousStyleId)
                revision = revision with { HasPreviousStyleId = true, PreviousStyleId = paragraph.StyleId };
            paragraph.ParagraphFormatRevision = revision;
        }
        paragraph.StyleId = styleId;
    }
}
