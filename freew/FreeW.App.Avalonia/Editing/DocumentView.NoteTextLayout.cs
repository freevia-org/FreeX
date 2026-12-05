using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Free.Shared.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // TextLine borrows shaped buffers from its run cache. Both remain owned until the last
    // native paint/PDF recording; measurement-only owners are retired after the observer returns.
    private sealed class NoteTextPlan(List<PreparedLiteralLine> lines, TextRunCache cache) : IDisposable
    {
        private readonly List<TextRunCache> _caches = [cache];
        public IReadOnlyList<PreparedLiteralLine> Lines => lines;
        public void Append(NoteTextPlan following)
        {
            lines.AddRange(following.Lines);
            _caches.AddRange(following._caches);
            following.ClearTransferredOwnership();
        }
        private void ClearTransferredOwnership() { lines.Clear(); _caches.Clear(); }
        public void Dispose()
        {
            try { foreach (var prepared in lines) prepared.Line.Dispose(); }
            finally
            {
                try { foreach (var ownedCache in _caches) ownedCache.Dispose(); }
                finally { lines.Clear(); _caches.Clear(); }
            }
        }
    }

    private sealed record NoteTextStyle(int Start, int End, RunFormatting Formatting);
    private sealed record NoteParagraphText(string Text, IReadOnlyList<NoteTextStyle> Styles,
        RunFormatting Mark, ParagraphFormatting Paragraph)
    {
        public VisualCaseProjection<NoteTextStyle>? SourceCase { get; init; }
    }

    private sealed class NoteLineSource(ITextSource source, int length) : ITextSource
    {
        // A selected physical line ends here. The next physical line owns any following empty
        // line; do not let the paragraph source synthesize a second EOF line for this slice.
        public TextRun? GetTextRun(int textSourceIndex) => textSourceIndex < length ? source.GetTextRun(textSourceIndex) : null;
    }

    private sealed class NoteEmptyParagraphSource(int offset) : ITextSource
    {
        // A layout-only terminator creates a real font-owned strut, not an authored model run.
        public TextRun? GetTextRun(int textSourceIndex) => textSourceIndex == offset ? new TextEndOfParagraph(1) : null;
    }

    private sealed class NoteJustification(double width) : JustificationProperties
    {
        public override double Width => width;
        public override void Justify(TextLine line)
        {
            // Only buffers owned by this line/cache are changed, through Avalonia's public
            // justification contract. The source text, formatting and cached model stay raw.
            var spaces = new List<(ShapedTextRun Run, int Index)>();
            var visibleEnd = line.Length - line.TrailingWhitespaceLength;
            var source = 0;
            foreach (var run in line.TextRuns)
            {
                if (run is ShapedTextRun shaped)
                    for (var index = 0; index < shaped.Text.Length && source + index < visibleEnd; index++)
                        if (shaped.Text.Span[index] == ' ')
                            spaces.Add((shaped, shaped.GlyphRun.FindGlyphIndex(index + shaped.GlyphRun.Metrics.FirstCluster)));
                source += run.Length;
            }
            if (spaces.Count == 0) return;
            var extra = Math.Max(0, width - line.WidthIncludingTrailingWhitespace) / spaces.Count;
            foreach (var (run, index) in spaces)
            {
                var glyph = run.ShapedBuffer[index];
                run.ShapedBuffer[index] = new GlyphInfo(glyph.GlyphIndex, glyph.GlyphCluster,
                    glyph.GlyphAdvance + extra, glyph.GlyphOffset);
                run.GlyphRun.GlyphInfos = run.ShapedBuffer;
            }
        }
    }

    private readonly List<NoteTextPlan> _noteTextPlans = [];
    private readonly List<string> _noteTextDiagnostics = [];

    /// <summary>Source-preserving note display limitations encountered in the current layout.</summary>
    public IReadOnlyList<string> NoteTextDiagnostics => _noteTextDiagnostics;

    private void ClearNoteTextLayouts()
    {
        _noteItems.Clear();
        _noteTableSurfaces.Clear();
        try { foreach (var plan in _noteTextPlans) plan.Dispose(); }
        finally { _noteTextPlans.Clear(); _noteTextDiagnostics.Clear(); }
    }

    private void NoteTextDiagnostic(string message)
    {
        if (!_noteTextDiagnostics.Contains(message, StringComparer.Ordinal)) _noteTextDiagnostics.Add(message);
    }

    internal string ResolveNoteDraftDisplayNumber(int id, bool footnote)
    {
        if (_laidOutWidth < 0) Relayout(FallbackWidth);
        if (footnote)
        {
            // Final physical note fragments already own the page-sensitive shared sequence.
            var fragment = _footnoteContinuationByBodyPage.Values.SelectMany(plan => plan.Pages)
                .SelectMany(page => page.Fragments).FirstOrDefault(item => item.NoteId == id);
            if (fragment is not null)
                return ComputeNoteDisplayNumber(fragment.SequenceIndex, _doc.FootnoteNumbering);
        }
        IReadOnlyList<int>? pageIds = null;
        if (footnote && _viewMode == DocumentViewMode.PrintLayout
            && _doc.FootnoteNumbering.NumberRestart == NoteNumberRestart.EachPage)
        {
            var page = ResolveNoteReferencePage(id, footnote: true);
            pageIds = _doc.Footnotes.Keys.Where(other => ResolveNoteReferencePage(other, footnote: true) == page).ToArray();
        }
        return ResolveNoteBodyMarkDisplayNumber(_doc, id, footnote, pageIds);
    }

    private DocumentNoteTextRange? ResolveNoteTextRange(IReadOnlyList<Paragraph> content, string displayNumber)
    {
        // Content is already canonical at the endnote/full-note entry points. Never recover source
        // ownership by matching repeated text, field results, or a reconstructed paragraph.
        foreach (var pair in _doc.Footnotes)
            if (ReferenceEquals(pair.Value.Content, content))
            {
                var projection = DocumentNoteTextProjection.Create(_doc, pair.Key, DocumentNoteRegionKind.Footnotes,
                    displayNumber.Length > 0 ? displayNumber : ResolveNoteBodyMarkDisplayNumber(_doc, pair.Key, isFootnote: true));
                return projection.Slice(0, projection.Text.Length);
            }
        foreach (var pair in _doc.Endnotes)
            if (ReferenceEquals(pair.Value.Content, content))
            {
                var projection = DocumentNoteTextProjection.Create(_doc, pair.Key, DocumentNoteRegionKind.Endnotes,
                    displayNumber.Length > 0 ? displayNumber : ResolveNoteBodyMarkDisplayNumber(_doc, pair.Key, isFootnote: false));
                return projection.Slice(0, projection.Text.Length);
            }
        return null;
    }

    private NoteParagraphText NoteParagraph(DocumentNoteTextRange range, DocumentNoteTextParagraph paragraph, bool suppressReferenceMarks = false)
    {
        var start = Math.Max(range.DisplayStartUtf16, paragraph.DisplayStartUtf16);
        var end = Math.Min(range.DisplayStartUtf16 + range.DisplayLengthUtf16,
            paragraph.DisplayStartUtf16 + paragraph.DisplayLengthUtf16);
        var text = range.Projection.Text.Substring(start, Math.Max(0, end - start));
        var styles = new List<NoteTextStyle>();
        foreach (var span in range.Spans)
        {
            if (span.ParagraphIndex == paragraph.ParagraphIndex && span.IsAtomic
                && span.DisplayLengthUtf16 > 0 && span.Kind != DocumentNoteTextSpanKind.FieldDisplay
                && span.Kind != DocumentNoteTextSpanKind.NoteReferenceMark
                && span.Kind != DocumentNoteTextSpanKind.Hidden)
                NoteTextDiagnostic("An inline object in a note cannot yet be rendered by the retained text layout.");
            if (span.ParagraphIndex != paragraph.ParagraphIndex || span.SourceRun is null
                || span.Kind == DocumentNoteTextSpanKind.Hidden || span.DisplayLengthUtf16 == 0) continue;
            var from = Math.Max(start, span.DisplayStartUtf16);
            var to = Math.Min(end, span.DisplayStartUtf16 + span.DisplayLengthUtf16);
            if (to <= from) continue;
            var formatting = DocumentRunFormattingResolver.ProjectForScript(span.EffectiveFormatting,
                range.Projection.Text.Substring(from, to - from));
            if (!string.IsNullOrEmpty(formatting.SymbolFont)) formatting = formatting with { FontFamily = formatting.SymbolFont };
            formatting = BodyDisplayFormatting(formatting, BodyHyperlink(span.SourceRun));
            styles.Add(new(from - start, to - start, formatting));
        }
        if (suppressReferenceMarks)
            foreach (var mark in range.Spans.Where(span => span.ParagraphIndex == paragraph.ParagraphIndex
                && span.Kind == DocumentNoteTextSpanKind.NoteReferenceMark && span.DisplayLengthUtf16 > 0)
                .OrderByDescending(span => span.DisplayStartUtf16))
            {
                var from = Math.Max(start, mark.DisplayStartUtf16) - start;
                var to = Math.Min(end, mark.DisplayStartUtf16 + mark.DisplayLengthUtf16) - start;
                if (to <= from) continue;
                text = text.Remove(from, to - from);
                var kept = new List<NoteTextStyle>();
                foreach (var style in styles)
                {
                    if (style.Start < from) kept.Add(style with { End = Math.Min(style.End, from) });
                    if (style.End > to) kept.Add(style with { Start = Math.Max(style.Start, to) - (to - from), End = style.End - (to - from) });
                }
                styles = kept;
            }
        return ProjectNoteCase(new(text, styles, paragraph.EffectiveMarkFormatting, paragraph.EffectiveFormatting));
    }

    private NoteParagraphText ProjectNoteCase(NoteParagraphText source)
    {
        if (source.Text.Length == 0 || !source.Styles.Any(style => style.Formatting.AllCaps || style.Formatting.SmallCaps)) return source;
        var tokens = source.Styles.Select(style => new VisualCaseToken<NoteTextStyle>(style,
            style.Start, style.End - style.Start, VisualCaseSourceMap.Identity(style.Start, style.End - style.Start),
            new VisualCaseFormat(style.Formatting.FontSizePt ?? DefaultFontSizePt,
                style.Formatting.AllCaps, style.Formatting.SmallCaps, style.Formatting.LanguageTag,
                source.Paragraph.Rtl, style.Formatting.Rtl))).ToArray();
        var projection = VisualCaseProjectionPlanner.Build(source.Text, tokens);
        if (projection.Issues.Count > 0)
            NoteTextDiagnostic("A note uses a case transformation outside the supported display projection; its source text is retained.");
        return source with
        {
            Text = projection.VisualText, SourceCase = projection,
            Styles = projection.Spans.Select(span => new NoteTextStyle(span.VisualStart,
                span.VisualStart + span.VisualLength,
                tokens[span.SourceTokenIndex].SourceToken.Formatting with { FontSizePt = span.VisualFontSizePoints })).ToArray(),
        };
    }

    private GenericTextRunProperties NoteTextProperties(RunFormatting formatting)
    {
        var original = BodyTextProperties(LayoutMetricFormatting(formatting));
        // Baseline alignment is part of the retained line, so native paint and PDF observe the
        // same shifted/shrunk glyphs and decorations rather than separately guessed note metrics.
        return new GenericTextRunProperties(original.Typeface, original.FontRenderingEmSize,
            original.TextDecorations, original.ForegroundBrush,
            backgroundBrush: string.IsNullOrEmpty(formatting.HighlightColorHex) ? null : BrushFor(formatting.HighlightColorHex),
            baselineAlignment: formatting.VerticalAlign switch
            {
                VerticalAlign.Superscript => BaselineAlignment.Superscript,
                VerticalAlign.Subscript => BaselineAlignment.Subscript,
                _ => BaselineAlignment.Baseline,
            }, cultureInfo: string.IsNullOrWhiteSpace(formatting.LanguageTag) ? original.CultureInfo
                : NoteCulture(formatting.LanguageTag), fontFeatures: BackendFontFeatures(formatting));
    }

    private static CultureInfo NoteCulture(string tag)
    {
        try { return CultureInfo.GetCultureInfo(tag); }
        catch (CultureNotFoundException) { return CultureInfo.CurrentCulture; }
    }

    private ITextSource NoteTextSource(NoteParagraphText paragraph,
        out List<(int Start, int End, TextRunProperties Properties)> spans)
    {
        spans = paragraph.Styles.Select(style => (style.Start, style.End,
            (TextRunProperties)NoteTextProperties(style.Formatting))).ToList();
        ITextSource source = new HeaderFooterTextSource(paragraph.Text, spans);
        var tracking = paragraph.Styles.Select(style => RunCharacterSpacingPlanner.ResolveAdvanceDip(style.Formatting, PxPerPoint)).Distinct().ToArray();
        if (tracking.Length == 1 && tracking[0] != 0)
        {
            if (!TryCreateTrackedBodySource(paragraph.Text, spans, tracking[0], out source))
                NoteTextDiagnostic("A note's character spacing cannot be represented by the current retained text layout.");
        }
        else if (tracking.Any(value => value != 0))
            NoteTextDiagnostic("Mixed character spacing in one note paragraph is not yet supported by the retained text layout.");
        if (paragraph.Styles.Any(style => RunBaselinePositionPlanner.ResolveOffsetDip(style.Formatting, PxPerPoint) != 0
            || style.Formatting.CharacterScalePercent is not (0 or 100)))
            NoteTextDiagnostic("A note uses baseline positioning or character scaling not yet supported by the retained text layout.");
        if (paragraph.Styles.Any(style => style.Formatting.DoubleStrikethrough
            || style.Formatting.CharacterBorder is not null || !string.IsNullOrEmpty(style.Formatting.CharacterShadingHex)))
            NoteTextDiagnostic("A note uses double strike, character borders or shading not yet supported by the retained text layout.");
        return source;
    }

    private GenericTextParagraphProperties NoteParagraphProperties(NoteParagraphText paragraph,
        TextWrapping wrapping, TextRunProperties defaults) => new(
        paragraph.Paragraph.Rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
        paragraph.Paragraph.Alignment switch
        {
            FreeW.Core.Model.TextAlignment.Center => global::Avalonia.Media.TextAlignment.Center,
            FreeW.Core.Model.TextAlignment.Right => global::Avalonia.Media.TextAlignment.Right,
            FreeW.Core.Model.TextAlignment.Justify => global::Avalonia.Media.TextAlignment.Justify,
            _ => global::Avalonia.Media.TextAlignment.Left,
        }, true, false, defaults, wrapping, 0, 0, 0);

    private NoteTextPlan FormatNoteParagraph(NoteParagraphText paragraph, double width, double firstInset, bool wrap = true, bool includeTrailingEmpty = true)
    {
        var source = NoteTextSource(paragraph, out var spans);
        var defaults = spans.Count > 0 ? spans[0].Properties : NoteTextProperties(paragraph.Mark);
        var properties = NoteParagraphProperties(paragraph, wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, defaults);
        var formatted = FormatLiteralTextLines(new NoteLineSource(source, paragraph.Text.Length), properties,
            line => (line == 0 ? firstInset : 0, Math.Max(1, width - (line == 0 ? firstInset : 0))),
            line => ApplyLineSpacing(line.Height, paragraph.Paragraph));
        var plan = new NoteTextPlan(formatted.Lines, formatted.ShapeCache);
        try
        {
            if (paragraph.Text.Length == 0 || includeTrailingEmpty && IsBodySoftLineBreak(paragraph.Text[^1]))
                plan.Append(FormatEmptyNoteLine(paragraph, width, paragraph.Text.Length == 0 ? firstInset : 0,
                    paragraph.Text.Length));
            return plan;
        }
        catch { plan.Dispose(); throw; }
    }

    private NoteTextPlan FormatEmptyNoteLine(NoteParagraphText paragraph, double width, double firstInset, int sourceOffset = 0)
    {
        var cache = new TextRunCache();
        TextLine? line = null;
        var available = Math.Max(1, width - firstInset);
        try
        {
            line = TextFormatter.Current.FormatLine(new NoteEmptyParagraphSource(sourceOffset), sourceOffset, available,
                NoteParagraphProperties(paragraph, TextWrapping.NoWrap, NoteTextProperties(paragraph.Mark)), null, cache)
                ?? throw new InvalidOperationException("The note formatter did not create its empty paragraph strut.");
            return new([new(line, firstInset, available, ApplyLineSpacing(line.Height, paragraph.Paragraph))], cache);
        }
        catch
        {
            try { line?.Dispose(); }
            finally { cache.Dispose(); }
            throw;
        }
    }

    private (int Length, double Width) ProbeNoteFirstLine(NoteParagraphText paragraph, double width)
    {
        var source = NoteTextSource(paragraph, out var spans);
        var defaults = spans.Count > 0 ? spans[0].Properties : NoteTextProperties(paragraph.Mark);
        var cache = new TextRunCache();
        TextLine? line = null;
        try
        {
            // Only request the first wrapped line. Formatting every remaining line here created
            // repeated tail-line allocations before the selected physical line was even emitted.
            line = TextFormatter.Current.FormatLine(new NoteLineSource(source, paragraph.Text.Length),
                0, width, NoteParagraphProperties(paragraph, TextWrapping.Wrap, defaults), null, cache);
            if (line is null || line.Length <= 0)
                throw new InvalidOperationException("Note wrapping did not advance its source range.");
            return (Math.Min(paragraph.Text.Length, line.Length), line.Width);
        }
        finally
        {
            try { line?.Dispose(); }
            finally { cache.Dispose(); }
        }
    }

    private static NoteParagraphText SliceNoteParagraph(NoteParagraphText paragraph, int start, int length, bool hyphen)
    {
        var end = start + length;
        var styles = paragraph.Styles.Where(style => style.Start < end && style.End > start)
            .Select(style => new NoteTextStyle(Math.Max(start, style.Start) - start,
                Math.Min(end, style.End) - start, style.Formatting)).ToList();
        var text = paragraph.Text.Substring(start, length);
        if (hyphen)
        {
            var formatting = styles.Count > 0 ? styles[^1].Formatting : paragraph.Mark;
            styles.Add(new(text.Length, text.Length + 1, formatting));
            text += "-";
        }
        return paragraph with { Text = text, Styles = styles };
    }

    private NoteTextPlan FormatNoteLine(NoteParagraphText paragraph, double width)
    {
        var source = NoteTextSource(paragraph, out var spans);
        var defaults = spans.Count > 0 ? spans[0].Properties : NoteTextProperties(paragraph.Mark);
        var formatted = FormatLiteralTextLines(new NoteLineSource(source, paragraph.Text.Length),
            NoteParagraphProperties(paragraph, TextWrapping.NoWrap, defaults),
            _ => (0, Math.Max(1, width)), line => ApplyLineSpacing(line.Height, paragraph.Paragraph));
        return new(formatted.Lines, formatted.ShapeCache);
    }

    private double MeasureNotePrefix(NoteParagraphText paragraph, int start, int length, bool hyphen)
    {
        var piece = SliceNoteParagraph(paragraph, start, length, hyphen);
        using var candidate = FormatNoteLine(piece with
        {
            Paragraph = piece.Paragraph with { Alignment = FreeW.Core.Model.TextAlignment.Left },
        }, double.PositiveInfinity);
        return candidate.Lines.Count == 0 ? 0 : candidate.Lines[0].Line.WidthIncludingTrailingWhitespace;
    }

    // The existing automatic-hyphenation planner still owns opportunities, zone and consecutive
    // limits. Candidate widths now come from the same rich shaper, not a uniform note font.
    private IEnumerable<(NoteTextPlan Plan, NoteParagraphText Paragraph, double Inset, bool Wrapped, int SourceStart, int SourceLength)> FormatHyphenatedNote(
        NoteParagraphText paragraph, double width, double firstInset, bool includeTrailingEmpty = true)
    {
        var offsets = AutomaticHyphenationDisplayPlanner.BuildBreakOffsets(paragraph.Text, _doc.Page, paragraph.Paragraph);
        var start = 0;
        var consecutive = 0;
        while (start < paragraph.Text.Length)
        {
            var inset = start == 0 ? firstInset : 0;
            var available = Math.Max(1, width - inset);
            var (length, naturalWidth) = ProbeNoteFirstLine(
                SliceNoteParagraph(paragraph, start, paragraph.Text.Length - start, false), available);
            var end = start + length;
            var hyphen = false;
            if (end < paragraph.Text.Length && !IsBodySoftLineBreak(paragraph.Text[end - 1]))
            {
                var wordStart = end;
                while (wordStart > start && !char.IsWhiteSpace(paragraph.Text[wordStart - 1])) wordStart--;
                var hasOrdinaryBreak = wordStart > start || char.IsWhiteSpace(paragraph.Text[end - 1]);
                if (AutomaticHyphenationDisplayPlanner.AllowsAutomaticLineBreak(_doc.Page, consecutive,
                    hasOrdinaryBreak, Math.Max(0, available - naturalWidth) / PxPerPoint))
                {
                    // A normal wrap ends before the next word. Consider that word as well; do not
                    // search for repeated text or lose the whitespace preceding the chosen prefix.
                    var wordEnd = end;
                    while (wordEnd < paragraph.Text.Length && char.IsWhiteSpace(paragraph.Text[wordEnd])
                        && !IsBodySoftLineBreak(paragraph.Text[wordEnd])) wordEnd++;
                    while (wordEnd < paragraph.Text.Length && !char.IsWhiteSpace(paragraph.Text[wordEnd])) wordEnd++;
                    var best = -1;
                    foreach (var offset in offsets)
                        if (offset > wordStart && offset < wordEnd && offset > start
                            && MeasureNotePrefix(paragraph, start, offset - start, true) <= available) best = offset;
                    if (best > start) { end = best; hyphen = true; }
                }
            }
            var piece = SliceNoteParagraph(paragraph, start, end - start, hyphen);
            yield return (FormatNoteLine(piece, available), piece, inset,
                end < paragraph.Text.Length && !IsBodySoftLineBreak(paragraph.Text[end - 1]), start, end - start);
            start = end;
            consecutive = hyphen ? consecutive + 1 : 0;
        }
        if (includeTrailingEmpty && paragraph.Text.Length > 0 && IsBodySoftLineBreak(paragraph.Text[^1]))
        {
            // Both automatic and ordinary wrapping use the same source-mark EOF strut.
            yield return (FormatEmptyNoteLine(paragraph, width, 0),
                paragraph with { Text = string.Empty, Styles = [] }, 0, false, paragraph.Text.Length, 0);
        }
    }

    private double LayoutRichNoteContent(string number, DocumentNoteTextRange range,
        double x, double y, double width, bool emitItems, NoteRowLayout layout, Action<NoteRenderItem>? observeItem,
        Paragraph? onlySourceParagraph = null, bool tableBold = false, bool wrap = true,
        bool terminalHyphen = false, bool suppressReferenceMarks = false)
    {
        var owned = new List<NoteTextPlan>();
        var itemStart = _noteItems.Count;
        void Publish(NoteRenderItem item)
        {
            observeItem?.Invoke(item);
            if (emitItems) _noteItems.Add(item);
        }
        var marker = RunFormatting.Default with
        {
            FontSizePt = layout.IsSpecified ? layout.FontSizePt : NoteFontSizePt,
            FontFamily = layout.IsSpecified ? layout.FontFamily : null,
            VerticalAlign = VerticalAlign.Superscript,
        };
        var markerText = range.Projection.HasExplicitReferenceMark || number.Length == 0 ? string.Empty : number + " ";
        var markerWidth = markerText.Length == 0 ? 0 : BuildForLayout(markerText, marker).WidthIncludingTrailingWhitespace;
        var firstParagraph = true;
        try
        {
            // A typed empty cell still owns its captured paragraph/mark snapshot even when a
            // zero-length text slice has no intersecting spans. Do not broaden generic Slice.
            IReadOnlyList<DocumentNoteTextParagraph> snapshots = onlySourceParagraph is null ? range.Paragraphs
                : new[] { range.Projection.Paragraphs.Single(snapshot => ReferenceEquals(snapshot.SourceParagraph, onlySourceParagraph)) };
            foreach (var snapshot in snapshots)
            {
                var paragraphEnd = snapshot.DisplayStartUtf16 + snapshot.DisplayLengthUtf16;
                var rangeEnd = range.DisplayStartUtf16 + range.DisplayLengthUtf16;
                var from = Math.Max(range.DisplayStartUtf16, snapshot.DisplayStartUtf16);
                var to = Math.Min(rangeEnd, paragraphEnd);
                if (to < from || to == from && snapshot.DisplayLengthUtf16 > 0) continue;
                var paragraph = NoteParagraph(range, snapshot, suppressReferenceMarks);
                if (terminalHyphen && to < paragraphEnd)
                    paragraph = SliceNoteParagraph(paragraph, 0, paragraph.Text.Length, true);
                if (tableBold)
                {
                    RunFormatting Bold(RunFormatting f) => (f.ExplicitlyOff & RunToggleOverrides.Bold) == 0 ? f with { Bold = true } : f;
                    paragraph = paragraph with { Mark = Bold(paragraph.Mark),
                        Styles = paragraph.Styles.Select(style => style with { Formatting = Bold(style.Formatting) }).ToArray() };
                }
                var startsParagraph = from == snapshot.DisplayStartUtf16;
                var endsParagraph = to == paragraphEnd;
                var pf = paragraph.Paragraph;
                if (startsParagraph) y += Math.Max(0, pf.SpaceBeforePt) * PxPerPoint;
                var paragraphDecorationTop = y;
                var indent = pf.IndentLeftPt * PxPerPoint;
                var firstIndent = startsParagraph ? pf.FirstLineIndentPt * PxPerPoint : 0;
                var left = x + indent;
                var available = Math.Max(1, width - indent - pf.IndentRightPt * PxPerPoint);
                var markerInset = firstParagraph && markerText.Length > 0 ? markerWidth : 0;
                if (firstParagraph && markerText.Length > 0)
                    Publish(new NoteRenderItem { Text = markerText, Fmt = marker, X = left + firstIndent, Y = y });
                // A hanging note marker occupies the hanging area; its text begins at the
                // paragraph's normal indent, matching the existing number/tab reservation.
                var firstInset = markerInset > 0 && firstIndent < 0 ? 0 : firstIndent + markerInset;

                void Place(NoteTextPlan plan, NoteParagraphText lineParagraph, double extraInset, bool wrapped = false)
                {
                    owned.Add(plan);
                    foreach (var prepared in plan.Lines)
                    {
                        var line = prepared.Line;
                        var end = Math.Min(lineParagraph.Text.Length, line.FirstTextSourceIndex + line.Length);
                        if (pf.Alignment == FreeW.Core.Model.TextAlignment.Justify && (wrapped
                            || end < lineParagraph.Text.Length && end > 0 && !IsBodySoftLineBreak(lineParagraph.Text[end - 1])))
                            line.Justify(new NoteJustification(prepared.Width));
                        Publish(new NoteRenderItem
                        {
                            Text = lineParagraph.Text.Substring(Math.Min(line.FirstTextSourceIndex, end), Math.Max(0, end - line.FirstTextSourceIndex)),
                            Fmt = lineParagraph.Mark, X = left + extraInset + prepared.ExtraInset, Y = y,
                            Line = line, NoteParagraph = lineParagraph,
                        });
                        y += prepared.Height;
                    }
                }

                if (paragraph.Text.Length == 0)
                    Place(FormatEmptyNoteLine(paragraph, available, firstInset), paragraph, 0);
                else if (wrap && _doc.Page.AutoHyphenation && !pf.SuppressAutoHyphens)
                    foreach (var piece in FormatHyphenatedNote(paragraph, available, firstInset, endsParagraph))
                        Place(piece.Plan, piece.Paragraph, piece.Inset, piece.Wrapped);
                else
                    Place(FormatNoteParagraph(paragraph, available, firstInset, wrap, endsParagraph), paragraph, 0);
                var paragraphDecoration = PlanNoteParagraphDecoration(range.Projection, snapshot.SourceParagraph,
                    pf, available, y - paragraphDecorationTop, endsParagraph ? Math.Max(0, pf.SpaceAfterPt) * PxPerPoint : 0);
                if (paragraphDecoration is not null)
                    Publish(new NoteRenderItem { X = left - 2, Y = paragraphDecorationTop,
                        ParagraphDecoration = paragraphDecoration });
                // Inter-paragraph spacing belongs to the source paragraph, not a flattened note
                // row. The enclosing note region still owns its existing final-note trailing gap.
                if (endsParagraph)
                    y += Math.Max(0, pf.SpaceAfterPt) * PxPerPoint;
                firstParagraph = false;
            }
            if (emitItems) { _noteTextPlans.AddRange(owned); owned.Clear(); }
            return y;
        }
        catch
        {
            if (emitItems && _noteItems.Count > itemStart) _noteItems.RemoveRange(itemStart, _noteItems.Count - itemStart);
            throw;
        }
        finally { foreach (var plan in owned) plan.Dispose(); }
    }

    private bool AppendRichNotePdf(NoteRenderItem note, List<PdfDrawOp> operations, int page,
        double pageHeightPt, ShapedPdfExportSource? fonts)
    {
        if (note.Line is not { } line || note.NoteParagraph is not { } paragraph) return false;
        if (_noteTextDiagnostics.Count > 0)
            throw new NotSupportedException(string.Join(" ", _noteTextDiagnostics));
        if (fonts is not null && TryRecordPdfGlyphText(context => line.Draw(context, new Point(note.X, note.Y)),
            page, pageHeightPt, fonts, out var recorded))
        {
            operations.AddRange(recorded);
            return true;
        }
        // The recorder can decline a physical font/brush. Preserve individual source formatting
        // and actual line geometry in that established non-shaped transport, never first-run style.
        var lineEnd = Math.Min(paragraph.Text.Length, line.FirstTextSourceIndex + line.Length);
        foreach (var style in paragraph.Styles)
        {
            var start = Math.Max(style.Start, line.FirstTextSourceIndex);
            var end = Math.Min(style.End, lineEnd);
            while (end > start && IsBodySoftLineBreak(paragraph.Text[end - 1])) end--;
            if (end <= start) continue;
            var fmt = style.Formatting;
            var face = (fmt.Bold, fmt.Italic) switch
            {
                (true, true) => PdfFontFace.BoldItalic, (true, false) => PdfFontFace.Bold,
                (false, true) => PdfFontFace.Italic, _ => PdfFontFace.Regular,
            };
            var text = paragraph.Text.Substring(start, end - start);
            var distance = line.GetDistanceFromCharacterHit(new CharacterHit(start));
            operations.Add(new PdfText((note.X + distance - _surfacePlan.RenderedPageLeftDip(page)) / PxPerPoint,
                pageHeightPt - (note.Y + line.Baseline - _surfacePlan.PageTopDip(page)) / PxPerPoint,
                LayoutMetricFormatting(fmt).FontSizePt ?? DefaultFontSizePt, face, ParseColor(fmt.ColorHex),
                text, PdfFontFamilyForFormatting(text, fmt)));
        }
        return true;
    }
}
