using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record PromptSectionOwner(Paragraph Paragraph, Section Section, SectionHeadersFooters Store);
    internal sealed class HeaderFooterTextInvocation
    {
        internal readonly ExternalMutationInvocation Source;
        internal readonly bool Footer;
        internal readonly SectionHeadersFooters Store;
        internal readonly PageSettings Page;
        private readonly PromptSectionOwner[] _sections;
        internal readonly HeaderFooter? OriginalSlot;
        private readonly SimplePromptStory? _simple;
        internal string InitialText => OriginalSlot?.PlainText ?? string.Empty;

        internal HeaderFooterTextInvocation(ExternalMutationInvocation source, bool footer)
        {
            Source = source; Footer = footer; Store = source.Document.FinalSectionHeadersFooters; Page = source.Document.Page;
            _sections = PromptSections(source.Document);
            OriginalSlot = PromptSlot(Store, footer); _simple = SimplePromptStory.Capture(OriginalSlot);
        }
        internal bool IsCurrent(DocumentView editor)
        {
            if (!editor.IsExternalMutationInvocationCurrent(Source, requireUnchangedSource: false)
                || editor.IsEditingLocked || !ReferenceEquals(Source.Document.Page, Page)
                || !ReferenceEquals(Source.Document.FinalSectionHeadersFooters, Store)
                || !PromptSections(Source.Document).SequenceEqual(_sections)
                || !ReferenceEquals(PromptSlot(Store, Footer), OriginalSlot)) return false;
            // Every source mutation must be bus-routed or attested. An unchanged available checkpoint
            // is sufficient for complex/opaque stories. A changed checkpoint requires complete proof
            // for the supported plain story; no flattening/hash/serialization guesses at opaque data.
            return editor.IsExternalMutationInvocationCurrent(Source)
                || _simple?.IsCurrent(OriginalSlot) == true;
        }
    }

    internal HeaderFooterTextInvocation? CaptureHeaderFooterTextInvocation(bool footer)
    {
        if (IsEditingLocked || CaptureExternalMutationInvocation() is not { } source) return null;
        var invocation = new HeaderFooterTextInvocation(source, footer);
        return IsExternalMutationInvocationCurrent(source) ? invocation : null;
    }

    internal void ApplyHeaderFooterText(HeaderFooterTextInvocation invocation, string text)
    {
        if (invocation.IsCurrent(this)) ApplyHeaderFooterText(invocation.Footer, text);
    }

    private static HeaderFooter? PromptSlot(SectionHeadersFooters store, bool footer) =>
        HeaderFooterDialogPlanner.GetSlot(store, footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header);

    // Sections creates a fresh final-section facade on every read. Pin actual stable model owners:
    // the final page/store plus the preceding section-break path, never that disposable facade.
    private static PromptSectionOwner[] PromptSections(TextDocument document) => document.Blocks
        .OfType<Paragraph>().Where(paragraph => paragraph.SectionBreak is not null)
        .Select(paragraph => new PromptSectionOwner(paragraph, paragraph.SectionBreak!, paragraph.SectionBreak!.HeadersFooters)).ToArray();

    private sealed class SimplePromptStory
    {
        private readonly PromptParagraph[] _paragraphs;
        private readonly bool _absent;
        private SimplePromptStory(PromptParagraph[] paragraphs, bool absent = false) { _paragraphs = paragraphs; _absent = absent; }
        internal static SimplePromptStory? Capture(HeaderFooter? story)
        {
            if (story is null) return new([], absent: true);
            if (!Supported(story) || story.Paragraphs.Sum(paragraph => (long)paragraph.Runs.Count) > 512) return null;
            return new(story.Paragraphs.Select(paragraph => new PromptParagraph(paragraph)).ToArray());
        }
        internal bool IsCurrent(HeaderFooter? story) => _absent ? story is null
            : story is not null && Supported(story) && story.Paragraphs.Count == _paragraphs.Length
                && _paragraphs.Select((paragraph, index) => paragraph.IsCurrent(story.Paragraphs[index])).All(current => current);
        private static bool Supported(HeaderFooter story) => !story.HasOrderedBlocks && story.Table is null
            && story.OriginalSource is null && story.Paragraphs.Count <= 64 && story.Paragraphs.All(PromptParagraph.Supported);
    }

    private sealed class PromptParagraph
    {
        private readonly object?[] _values;
        private readonly TabStop[] _tabs;
        private readonly string[] _bookmarks;
        private readonly BookmarkBoundary[] _boundaries;
        private readonly object?[][] _runs;
        internal PromptParagraph(Paragraph paragraph)
        {
            _values = Read(paragraph); _tabs = paragraph.Formatting.TabStops.ToArray();
            _bookmarks = paragraph.BookmarkNames.ToArray(); _boundaries = paragraph.BookmarkBoundaries.ToArray();
            _runs = paragraph.Runs.Select(ReadRun).ToArray();
        }
        internal bool IsCurrent(Paragraph paragraph) => Supported(paragraph) && _values.SequenceEqual(Read(paragraph))
            && _tabs.SequenceEqual(paragraph.Formatting.TabStops) && _bookmarks.SequenceEqual(paragraph.BookmarkNames)
            && _boundaries.SequenceEqual(paragraph.BookmarkBoundaries) && _runs.Length == paragraph.Runs.Count
            && _runs.Select((values, index) => values.SequenceEqual(ReadRun(paragraph.Runs[index]))).All(current => current);
        internal static bool Supported(Paragraph paragraph) => paragraph.BlockContentControl is null && paragraph.BlockCustomXml is null
            && paragraph.SpanningFieldStart is null && paragraph.SpanningFieldOwner is null && !paragraph.EndsSpanningField
            && paragraph.DropCap is null && paragraph.Frame is null && paragraph.LegacyTextBoxFrame is null
            && paragraph.SectionBreak is null && paragraph.PreservedNumbering is null && paragraph.ParagraphFormatRevision is null
            && paragraph.Formatting.TabStops.Count <= 64 && paragraph.BookmarkNames.Count <= 64 && paragraph.BookmarkBoundaries.Count <= 128
            && paragraph.Runs.Count <= 512 && paragraph.Runs.All(SupportedRun);
        private static object?[] Read(Paragraph paragraph) => [paragraph, paragraph.Formatting, paragraph.StyleId,
            paragraph.FrameHorizontalAlignment, paragraph.MarkFormatting, paragraph.MarkRevision, paragraph.MarkRevisionAuthor, paragraph.MarkRevisionDateXml];
        private static bool SupportedRun(Run run) => run.Image is null && run.Equation is null && run.Shape is null
            && run.WordArt is null && run.Ruby is null && run.Chart is null && run.EmbeddedObject is null && run.SmartArt is null
            && run.PreservedDrawing is null && run.PreservedDrawingPreview is null && run.DrawingGroup is null && run.SubDocument is null
            && run.TableFormula is null && run.Citation is null && run.CrossReference is null && run.ComplexField is null
            && run.Control is null && run.FormatRevision is null && run.NestedRevision is null
            && run.FootnoteId is null && run.EndnoteId is null && run.NoteReferenceMark is null
            && run.CommentId is null && !run.IsCommentReference;
        private static object?[] ReadRun(Run run) => [run, run.Text, run.Formatting, run.StyleId,
            run.HyperlinkUrl, run.HyperlinkAnchor, run.HyperlinkTooltip, run.FieldKind, run.FieldLocked, run.FieldCodeVisible,
            run.FootnoteId, run.EndnoteId, run.NoteReferenceMark, run.CommentId, run.IsCommentReference,
            run.IsPageBreak, run.IsColumnBreak, run.Revision, run.RevisionAuthor, run.RevisionDateXml, run.MoveRevisionId];
    }
}
