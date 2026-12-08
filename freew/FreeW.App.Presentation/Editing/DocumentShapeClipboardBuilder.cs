using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

public sealed record DocumentShapeClipboardDocuments(string Text, TextDocument? RichDocument,
    TextDocument? NativeDocument, string? RefusalReason);

/// <summary>Selection fragments for typed drawing text. Raw source ranges never stand in for a
/// partial atomic display range. Native payload policy and selected paragraph marks stay explicit.</summary>
public static class DocumentShapeClipboardBuilder
{
    public static DocumentShapeClipboardDocuments Build(TextDocument source, IReadOnlyList<DocumentFormattingTextRange> ranges)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(ranges);
        if (ranges.Count == 0) return new(string.Empty, null, null, "The selection is empty.");
        var selected = new List<Paragraph>(); var text = new List<string>(); string? refusal = null;
        if (ranges.Any(range => range.Paragraph.BookmarkNames.Count != 0 || range.Paragraph.BookmarkBoundaries.Count != 0))
            refusal = "The original source requires complete bookmark/reference remapping.";
        var seen = new HashSet<Paragraph>(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < ranges.Count; index++)
        {
            var range = ranges[index]; var paragraph = range.Paragraph; var length = paragraph.PlainText.Length;
            if (!seen.Add(paragraph) || range.StartOffset < 0 || range.EndOffset < range.StartOffset || range.EndOffset > length
                || index + 1 < ranges.Count && !range.IncludesParagraphMark)
                return new(string.Empty, null, null, "The selection has an invalid or ambiguous paragraph range.");
            if (SplitsSurrogate(paragraph.PlainText, range.StartOffset) || SplitsSurrogate(paragraph.PlainText, range.EndOffset))
                return new(string.Empty, null, null, "The selected boundary splits a Unicode scalar.");
            text.Add(paragraph.PlainText[range.StartOffset..range.EndOffset]);
            var position = 0;
            foreach (var run in paragraph.Runs)
            {
                var end = position + run.Text.Length;
                if (StoryParagraphRunEditPlanner.IsAtomic(run)
                    && (range.StartOffset > position && range.StartOffset < end || range.EndOffset > position && range.EndOffset < end))
                    refusal ??= "A partial atomic cache cannot become a native field or drawing fragment.";
                if (run.Text.Length == 0 && StoryParagraphRunEditPlanner.IsAtomic(run)
                    && position >= range.StartOffset && position <= range.EndOffset
                    && !(range.StartOffset == 0 && range.EndOffset == length || range.IncludesParagraphMark))
                    refusal ??= "The raw range does not identify a selected zero-width atomic owner.";
                position = end;
            }
            var copy = range.StartOffset == 0 && range.EndOffset == length
                ? DocumentModelCloner.CloneParagraph(paragraph, RevisionClonePolicy.Preserve)
                : DocumentModelCloner.CloneParagraphTextRange(paragraph, range.StartOffset, range.EndOffset, RevisionClonePolicy.Preserve);
            if (!range.IncludesParagraphMark) ClearMark(copy);
            selected.Add(copy);
        }
        if (ranges[^1].IncludesParagraphMark)
        {
            // A standalone document has no final-pilcrow selection flag. Materialize the final
            // selected break as one more empty fragment, without borrowing an unselected mark.
            selected.Add(new Paragraph()); text.Add(string.Empty);
        }
        var plain = string.Join("\n", text);
        var rich = new TextDocument();
        for (var index = 0; index < selected.Count; index++)
        {
            var paragraph = selected[index]; var display = new Paragraph
            { Formatting = DocumentParagraphFormattingResolver.Resolve(source, paragraph) };
            foreach (var run in paragraph.Runs)
                if (run.Text.Length > 0) display.Runs.Add(new Run(run.Text, DocumentRunFormattingResolver.Resolve(source, paragraph, run)));
            rich.Blocks.Add(display);
        }
        if (!StoryParagraphRichPastePlanner.AreSupportedParagraphs(selected, out var unsupported)) refusal ??= unsupported;
        if (source.DefaultRun.TextEffects is not null) refusal ??= "The default font context has unsupported effect resources.";
        if (refusal is not null) return new(plain, rich, null, refusal);
        IReadOnlyList<Paragraph> detached;
        try { detached = StoryParagraphRichPastePlanner.CloneParagraphs(selected); }
        catch (ArgumentException error) { return new(plain, rich, null, error.Message); }
        var native = new TextDocument(); DocumentModelCloner.CopyShellBase(source, native);
        native.Theme = source.Theme with { }; native.ThemeScriptFonts = source.ThemeScriptFonts is { } scripts ? scripts with { } : null;
        native.DefaultParagraph = source.DefaultParagraph with { TabStops = source.DefaultParagraph.TabStops.ToArray() };
        native.Styles.Clear();
        // Copy definitions, not canonical mutable catalog entries. Unknown style dependencies
        // remain an explicit native refusal; they do not get replaced by a same-named fallback.
        if (!ShapeClipboardStylePlanner.TryCloneClosure(source, detached, out var styles, out refusal)) return new(plain, rich, null, refusal);
        foreach (var pair in styles) native.Styles.Add(pair.Key, pair.Value);
        foreach (var paragraph in detached) native.Blocks.Add(paragraph);
        foreach (var font in source.EmbeddedFonts) native.EmbeddedFonts.Add(font with
        { Regular = font.Regular?.ToArray(), Bold = font.Bold?.ToArray(), Italic = font.Italic?.ToArray(), BoldItalic = font.BoldItalic?.ToArray() });
        return new(plain, rich, native, null);
    }
    private static void ClearMark(Paragraph paragraph)
    { paragraph.MarkFormatting = null; paragraph.MarkRevision = RevisionKind.None; paragraph.MarkRevisionAuthor = null; paragraph.MarkRevisionDateXml = null; }
    private static bool SplitsSurrogate(string text, int offset) => offset > 0 && offset < text.Length
        && char.IsHighSurrogate(text[offset - 1]) && char.IsLowSurrogate(text[offset]);
}
