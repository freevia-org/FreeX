using System.Text;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

public enum DocumentNoteTextSpanKind
{
    Literal,
    Whitespace,
    Tab,
    SoftBreak,
    ParagraphBreak,
    FieldDisplay,
    Hidden,
    NoteReferenceMark,
}

/// <summary>
/// Captured visible text and formatting with canonical source ownership. Offsets are UTF-16, not
/// grapheme indexes. An atomic display slice always addresses its entire source run, even when the
/// visible field result/code wraps or is split between physical pages.
/// </summary>
public sealed record DocumentNoteTextSpan(
    Paragraph SourceParagraph,
    int ParagraphIndex,
    Run? SourceRun,
    int RunIndex,
    int SourceStartUtf16,
    int SourceLengthUtf16,
    int DisplayStartUtf16,
    string DisplayText,
    RunFormatting EffectiveFormatting,
    DocumentNoteTextSpanKind Kind,
    bool IsAtomic)
{
    public int DisplayLengthUtf16 => DisplayText.Length;
    public bool HasOneToOneSourceMapping => SourceRun is not null && !IsAtomic
        && Kind != DocumentNoteTextSpanKind.Hidden && SourceLengthUtf16 == DisplayLengthUtf16;
}

/// <summary>Empty paragraphs remain addressable without inventing a model run.</summary>
public sealed record DocumentNoteTextParagraph(
    Paragraph SourceParagraph,
    int ParagraphIndex,
    int DisplayStartUtf16,
    int DisplayLengthUtf16,
    ParagraphFormatting EffectiveFormatting,
    RunFormatting EffectiveMarkFormatting);

/// <summary>
/// An immutable display snapshot referencing the original note/paragraph/run objects. Rebuild it
/// after source edits; it neither mutates those objects nor substitutes cloned paragraphs. The
/// legacy automatic reference label is outside this coordinate space. An explicit note-side marker
/// owns an atomic display interval at its authored source-run position, without changing its empty text.
/// </summary>
public sealed class DocumentNoteTextProjection
{
    private DocumentNoteTextProjection(int noteId, DocumentNoteRegionKind kind, Footnote? footnote,
        Endnote? endnote, string text, DocumentNoteTextSpan[] spans, DocumentNoteTextParagraph[] paragraphs,
        bool hasExplicitReferenceMark)
    {
        NoteId = noteId;
        Kind = kind;
        SourceFootnote = footnote;
        SourceEndnote = endnote;
        Text = text;
        Spans = Array.AsReadOnly(spans);
        Paragraphs = Array.AsReadOnly(paragraphs);
        HasExplicitReferenceMark = hasExplicitReferenceMark;
    }

    public int NoteId { get; }
    public DocumentNoteRegionKind Kind { get; }
    public Footnote? SourceFootnote { get; }
    public Endnote? SourceEndnote { get; }
    public string Text { get; }
    public IReadOnlyList<DocumentNoteTextSpan> Spans { get; }
    public IReadOnlyList<DocumentNoteTextParagraph> Paragraphs { get; }
    /// <summary>Any authored note-side marker suppresses the legacy synthesized leading label.</summary>
    public bool HasExplicitReferenceMark { get; }

    public static DocumentNoteTextProjection Create(TextDocument document, int noteId, DocumentNoteRegionKind kind)
    {
        ArgumentNullException.ThrowIfNull(document);
        var footnote = kind switch
        {
            DocumentNoteRegionKind.Footnotes => true,
            DocumentNoteRegionKind.Endnotes => false,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var options = footnote ? document.FootnoteNumbering : document.EndnoteNumbering;
        // Callers without a physical page use the existing shared sequence approximation. A page
        // region supplies its already-resolved number through the overload below instead.
        var sequence = DocumentNoteRegionPlanner.ComputeSequenceById(document, footnote);
        return Create(document, noteId, kind, DocumentNoteRegionPlanner.ComputeDisplayNumber(
            sequence.TryGetValue(noteId, out var value) ? value : Math.Max(1, options.StartAt), options));
    }

    /// <summary>Uses the owning region's resolved number, including its physical-page restart policy.</summary>
    public static DocumentNoteTextProjection Create(TextDocument document, int noteId,
        DocumentNoteRegionKind kind, string displayNumber)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(displayNumber);
        Footnote? footnote = null;
        Endnote? endnote = null;
        IReadOnlyList<Paragraph> content;
        if (kind == DocumentNoteRegionKind.Footnotes)
        {
            footnote = document.Footnotes[noteId];
            content = footnote.Content;
        }
        else if (kind == DocumentNoteRegionKind.Endnotes)
        {
            endnote = document.Endnotes[noteId];
            content = endnote.Content;
        }
        else
            throw new ArgumentOutOfRangeException(nameof(kind));

        var text = new StringBuilder();
        var spans = new List<DocumentNoteTextSpan>();
        var paragraphs = new List<DocumentNoteTextParagraph>();
        for (var paragraphIndex = 0; paragraphIndex < content.Count; paragraphIndex++)
        {
            var paragraph = content[paragraphIndex];
            var mark = DocumentRunFormattingResolver.Resolve(document, paragraph, ParagraphMarkFormatting.GetRawSeed(paragraph));
            if (paragraphIndex > 0)
            {
                var previous = paragraphs[^1];
                spans.Add(new(previous.SourceParagraph, previous.ParagraphIndex, null, -1, 0, 0,
                    text.Length, Environment.NewLine, previous.EffectiveMarkFormatting,
                    DocumentNoteTextSpanKind.ParagraphBreak, false));
                text.Append(Environment.NewLine);
            }
            var paragraphStart = text.Length;
            for (var runIndex = 0; runIndex < paragraph.Runs.Count; runIndex++)
            {
                var run = paragraph.Runs[runIndex];
                var formatting = DocumentRunFormattingResolver.Resolve(document, paragraph, run);
                // Preserve the established note visibility policy exactly; effective formatting is
                // retained separately, not used to invent a different hidden-text projection.
                if (DocumentNoteRegionPlanner.IsRunHidden(document, paragraph, run))
                {
                    spans.Add(new(paragraph, paragraphIndex, run, runIndex, 0, run.Text.Length,
                        text.Length, string.Empty, formatting, DocumentNoteTextSpanKind.Hidden, true));
                    continue;
                }
                if (run.NoteReferenceMark is { } reference)
                {
                    // A marker of the other story kind is ignored, not assigned this note's number.
                    var markerText = reference == (kind == DocumentNoteRegionKind.Footnotes
                        ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote) ? displayNumber : string.Empty;
                    spans.Add(new(paragraph, paragraphIndex, run, runIndex, 0, run.Text.Length,
                        text.Length, markerText, formatting, DocumentNoteTextSpanKind.NoteReferenceMark, true));
                    text.Append(markerText);
                    continue;
                }
                var display = DocumentNoteRegionPlanner.ResolveRunDisplayText(run);
                var atomic = run.FieldCodeVisible || StoryParagraphRunEditPlanner.IsAtomic(run);
                if (run.FieldCodeVisible || run.FieldKind != RunFieldKind.None || run.ComplexField is not null)
                {
                    spans.Add(new(paragraph, paragraphIndex, run, runIndex, 0, run.Text.Length,
                        text.Length, display, formatting, DocumentNoteTextSpanKind.FieldDisplay, true));
                    text.Append(display);
                    continue;
                }
                if (display.Length == 0)
                    spans.Add(new(paragraph, paragraphIndex, run, runIndex, 0, run.Text.Length,
                        text.Length, string.Empty, formatting, DocumentNoteTextSpanKind.Literal, atomic));
                for (var start = 0; start < display.Length;)
                {
                    var kindOfSpan = KindOf(display[start]);
                    var end = start + 1;
                    while (end < display.Length && KindOf(display[end]) == kindOfSpan) end++;
                    var piece = display[start..end];
                    spans.Add(new(paragraph, paragraphIndex, run, runIndex,
                        atomic ? 0 : start, atomic ? run.Text.Length : piece.Length,
                        text.Length, piece, formatting, kindOfSpan, atomic));
                    text.Append(piece);
                    start = end;
                }
            }
            paragraphs.Add(new(paragraph, paragraphIndex, paragraphStart, text.Length - paragraphStart,
                DocumentParagraphFormattingResolver.Resolve(document, paragraph), mark));
        }
        return new(noteId, kind, footnote, endnote, text.ToString(), spans.ToArray(), paragraphs.ToArray(),
            content.Any(paragraph => paragraph.Runs.Any(run => run.NoteReferenceMark is not null)));
    }

    public DocumentNoteTextRange Slice(int displayStartUtf16, int displayLengthUtf16)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(displayStartUtf16);
        ArgumentOutOfRangeException.ThrowIfNegative(displayLengthUtf16);
        if (displayStartUtf16 > Text.Length || displayLengthUtf16 > Text.Length - displayStartUtf16)
            throw new ArgumentOutOfRangeException(nameof(displayLengthUtf16));
        var end = displayStartUtf16 + displayLengthUtf16;
        var spans = new List<DocumentNoteTextSpan>();
        foreach (var span in Spans)
        {
            if (span.DisplayLengthUtf16 == 0)
            {
                if (span.DisplayStartUtf16 >= displayStartUtf16 && (span.DisplayStartUtf16 < end
                    || end == Text.Length && span.DisplayStartUtf16 == end)) spans.Add(span);
                continue;
            }
            var start = Math.Max(displayStartUtf16, span.DisplayStartUtf16);
            var stop = Math.Min(end, span.DisplayStartUtf16 + span.DisplayLengthUtf16);
            if (stop <= start) continue;
            var offset = start - span.DisplayStartUtf16;
            spans.Add(span with
            {
                DisplayStartUtf16 = start,
                DisplayText = span.DisplayText.Substring(offset, stop - start),
                SourceStartUtf16 = span.IsAtomic || span.SourceRun is null ? span.SourceStartUtf16 : span.SourceStartUtf16 + offset,
                SourceLengthUtf16 = span.IsAtomic || span.SourceRun is null ? span.SourceLengthUtf16 : stop - start,
            });
        }
        return new(this, displayStartUtf16, displayLengthUtf16, spans.ToArray());
    }

    private static DocumentNoteTextSpanKind KindOf(char character) => character switch
    {
        '\t' => DocumentNoteTextSpanKind.Tab,
        '\r' or '\n' or '\v' or '\u2028' => DocumentNoteTextSpanKind.SoftBreak,
        _ when char.IsWhiteSpace(character) => DocumentNoteTextSpanKind.Whitespace,
        _ => DocumentNoteTextSpanKind.Literal,
    };
}

/// <summary>A known interval in one projection; span display offsets remain note-global.</summary>
public sealed class DocumentNoteTextRange
{
    internal DocumentNoteTextRange(DocumentNoteTextProjection projection, int start, int length, DocumentNoteTextSpan[] spans)
    {
        Projection = projection;
        DisplayStartUtf16 = start;
        DisplayLengthUtf16 = length;
        Spans = Array.AsReadOnly(spans);
        Paragraphs = Array.AsReadOnly(projection.Paragraphs.Where(paragraph =>
            spans.Any(span => span.ParagraphIndex == paragraph.ParagraphIndex)
            || paragraph.DisplayStartUtf16 < start + length
                && paragraph.DisplayStartUtf16 + paragraph.DisplayLengthUtf16 > start
            || paragraph.DisplayStartUtf16 >= start
                && (paragraph.DisplayStartUtf16 < start + length
                    || start + length == projection.Text.Length && paragraph.DisplayStartUtf16 == start + length)).ToArray());
    }
    public DocumentNoteTextProjection Projection { get; }
    public int DisplayStartUtf16 { get; }
    public int DisplayLengthUtf16 { get; }
    public string Text => Projection.Text.Substring(DisplayStartUtf16, DisplayLengthUtf16);
    public IReadOnlyList<DocumentNoteTextSpan> Spans { get; }
    public IReadOnlyList<DocumentNoteTextParagraph> Paragraphs { get; }
}
