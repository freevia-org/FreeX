using System.Text;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

/// <summary>Capability boundary for a staged note, whose Apply transfers paragraphs but no document resources.</summary>
public static class DocumentNoteClipboardPastePlanner
{
    public static bool TryGetLiteralParagraph(TextDocument source, TextDocument destination,
        Paragraph destinationParagraph, out Paragraph? paragraph)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(destinationParagraph);
        paragraph = null;
        if (source.Blocks.Count != 1 || source.Blocks[0] is not Paragraph candidate
            || candidate.PlainText.Length == 0 || !IsIndependentParagraph(candidate)
            || DocumentParagraphFormattingResolver.Resolve(source, candidate).ListKind != ListKind.None)
            return false;
        foreach (var run in candidate.Runs)
        {
            if (!IsIndependentLiteral(run)) return false;
            var sourceFormat = DocumentRunFormattingResolver.Resolve(source, candidate, run);
            var destinationFormat = DocumentRunFormattingResolver.Resolve(destination, destinationParagraph, run);
            // Validate inheritance without materializing it into the authored run or changing its raw spelling.
            if (sourceFormat.ThemeFonts is not null || sourceFormat.ThemeColor is not null
                || HasResourceEffects(sourceFormat.TextEffects)
                || ActiveScriptContext(sourceFormat, run.Text) != ActiveScriptContext(destinationFormat, run.Text)
                || !FontsAvailable(source, destination, DocumentRunFormattingResolver.ProjectForScript(sourceFormat, run.Text))) return false;
            if (ContainsEastAsianScript(run.Text)
                && !FontsAvailable(source, destination, sourceFormat with
                { FontFamily = sourceFormat.EastAsiaFontFamily ?? sourceFormat.FontFamily })) return false;
        }
        paragraph = candidate;
        return true;
    }

    private static RunFormatting ActiveScriptContext(RunFormatting format, string text) => format with
    {
        // These are comparison copies only. Unused script defaults must not reject Latin/Greek
        // text, while an active slot includes its real primary-family fallback before comparison.
        EastAsiaFontFamily = ContainsEastAsianScript(text) ? format.EastAsiaFontFamily ?? format.FontFamily : null,
        ComplexScriptFontFamily = format.Rtl || DocumentRunFormattingResolver.ContainsComplexScript(text)
            ? format.ComplexScriptFontFamily ?? format.FontFamily : null,
    };

    private static bool ContainsEastAsianScript(string text)
    {
        // Conservatively retain the East Asian dependency for CJK/kana/bopomofo/yi blocks,
        // Hangul, compatibility/fullwidth forms, and supplementary East Asian ideographs.
        // This is a dependency guard, not a font substitution or shaping implementation.
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is (>= 0x1100 and <= 0x11FF) or (>= 0x2E80 and <= 0xA4CF)
                or (>= 0xA960 and <= 0xA97F) or (>= 0xAC00 and <= 0xD7FF)
                or (>= 0xF900 and <= 0xFAFF) or (>= 0xFE10 and <= 0xFE6F)
                or (>= 0xFF00 and <= 0xFFEF) or (>= 0x17000 and <= 0x18DFF)
                or (>= 0x1AFF0 and <= 0x1B2FF) or (>= 0x20000 and <= 0x3FFFF)) return true;
        }
        return false;
    }

    private static bool IsIndependentParagraph(Paragraph paragraph) =>
        paragraph.StyleId is null && paragraph.Formatting.ListKind == ListKind.None
        && paragraph.PreservedNumbering is null && paragraph.SectionBreak is null && paragraph.DropCap is null
        && paragraph.BlockContentControl is null && paragraph.BlockCustomXml is null
        && paragraph.BookmarkNames.Count == 0 && paragraph.BookmarkBoundaries.Count == 0
        && paragraph.ParagraphFormatRevision is null && paragraph.MarkRevision == RevisionKind.None
        && paragraph.SpanningFieldStart is null && paragraph.SpanningFieldOwner is null && !paragraph.EndsSpanningField;

    private static bool IsIndependentLiteral(Run run) =>
        !RevisionEditPlanner.RunCarriesNonTextContent(run)
        && run.StyleId is null && run.FootnoteId is null && run.EndnoteId is null
        && run.Citation is null && run.CommentId is null && !run.IsCommentReference
        && !run.IsPageBreak && !run.IsColumnBreak && run.MoveRevisionId is null && run.Revision == RevisionKind.None
        && run.FormatRevision is null && run.NestedRevision is null
        && run.PreservedDrawingPreview is null
        && run.HyperlinkUrl is null && run.HyperlinkAnchor is null && run.HyperlinkTooltip is null
        && run.Formatting.ThemeFonts is null && run.Formatting.ThemeColor is null
        && !HasResourceEffects(run.Formatting.TextEffects);

    private static bool HasResourceEffects(RunTextEffects? effects) => effects is not null
        && (effects.Glow is not null || effects.Shadow is not null || effects.Reflection is not null
            || effects.Outline is not null || effects.Fill is not null || effects.Scene3D is not null || effects.Props3D is not null);

    private static bool FontsAvailable(TextDocument source, TextDocument destination, RunFormatting format)
    {
        // Use the canonical script projection's actually selected family/weight. Unused embedded
        // regular/italic faces and unreferenced families do not become paste dependencies.
        if (string.IsNullOrEmpty(format.FontFamily) || format.SymbolFont is not null) return false;
        foreach (var font in source.EmbeddedFonts.Where(font =>
            string.Equals(font.Family, format.FontFamily, StringComparison.OrdinalIgnoreCase)))
        {
            var existing = destination.EmbeddedFonts.FirstOrDefault(font =>
                string.Equals(font.Family, format.FontFamily, StringComparison.OrdinalIgnoreCase));
            var required = SelectedFace(font, format);
            // A missing requested face would require a renderer-specific fallback/synthesis policy.
            if (required is null || existing is null || !Matches(required, SelectedFace(existing, format))) return false;
        }
        return true;
    }

    private static byte[]? SelectedFace(EmbeddedFont font, RunFormatting format) => (format.Bold, format.Italic) switch
    {
        (true, true) => font.BoldItalic,
        (true, false) => font.Bold,
        (false, true) => font.Italic,
        _ => font.Regular,
    };

    private static bool Matches(byte[] required, byte[]? available) =>
        required.Length > 0 && available is { Length: > 0 } && required.AsSpan().SequenceEqual(available);
}
