using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

/// <summary>Builds a destination-styled copy of ordinary rich clipboard paragraphs.</summary>
public static class DocumentPasteFormatting
{
    public static TextDocument? Merge(
        TextDocument source, TextDocument destination, Paragraph paragraph, int offset)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(paragraph);

        // Non-text stories and objects require their own import rules. Let the caller use
        // its existing text fallback rather than silently losing their associated parts.
        if (source.Blocks.Count == 0 || source.Blocks.Any(block => block is not Paragraph)
            || source.Blocks.Cast<Paragraph>().Any(p => p.SectionBreak is not null
                || p.Runs.Any(r => r.Image is not null || r.Equation is not null || r.Shape is not null
                    || r.WordArt is not null || r.Ruby is not null || r.Chart is not null
                    || r.SmartArt is not null || r.EmbeddedObject is not null
                    || r.PreservedDrawing is not null || r.DrawingGroup is not null || r.CommentId is not null
                    || r.FootnoteId is not null || r.EndnoteId is not null || r.Control is not null
                    || r.FieldKind != RunFieldKind.None || r.ComplexField is not null
                    || r.Revision != RevisionKind.None)))
            return null;

        var position = 0;
        Run? atCaret = null;
        foreach (var run in paragraph.Runs)
        {
            atCaret = run;
            position += run.Text.Length;
            if (position >= Math.Max(0, offset))
                break;
        }
        var target = atCaret is null
            ? DocumentRunFormattingResolver.Resolve(destination, paragraph, RunFormatting.Default)
            : DocumentRunFormattingResolver.Resolve(destination, paragraph, atCaret);
        var result = new TextDocument();
        DocumentModelCloner.CopyShellBase(destination, result);
        foreach (var sourceParagraph in source.Blocks.Cast<Paragraph>())
        {
            var copy = new Paragraph { StyleId = paragraph.StyleId, Formatting = paragraph.Formatting };
            var cloned = DocumentModelCloner.CloneParagraph(sourceParagraph, RevisionClonePolicy.Preserve);
            for (var i = 0; i < cloned.Runs.Count; i++)
            {
                var run = cloned.Runs[i];
                var original = sourceParagraph.Runs[i];
                var emphasis = DocumentRunFormattingResolver.Resolve(source, sourceParagraph, original);
                run.StyleId = null;
                run.Formatting = target with
                {
                    Bold = emphasis.Bold || target.Bold,
                    Italic = emphasis.Italic || target.Italic,
                    Underline = emphasis.Underline || target.Underline,
                    Strikethrough = emphasis.Strikethrough || target.Strikethrough,
                    VerticalAlign = emphasis.VerticalAlign != VerticalAlign.Baseline
                        ? emphasis.VerticalAlign : target.VerticalAlign
                };
                copy.Runs.Add(run);
            }
            result.Blocks.Add(copy);
        }
        return result;
    }
}
