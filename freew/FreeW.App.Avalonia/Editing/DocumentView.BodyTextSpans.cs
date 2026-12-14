using System.Collections.Immutable;
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Media.TextFormatting.Unicode;
using Free.Shared.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Proofing;
using FreeW.Core.Model;
using ModelAlignment = FreeW.Core.Model.TextAlignment;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private readonly List<BodyTextLine> _bodyTextLines = [];
    private readonly List<TextRunCache> _bodyTextRunCaches = [];
    // Offset is semantic; LineStart/LineEnd identify the retained visual line after reflow.
    private sealed record BodyCaretAffinity(int Block, int Offset, int LineStart, int LineEnd);
    private BodyCaretAffinity? _bodyCaretAffinity;
    private BodyCaretAffinity? _pendingBodyHitAffinity;

    private void ValidateBodyCaretAffinity()
    {
        _pendingBodyHitAffinity = null;
        if (_bodyCaretAffinity is { } affinity && (_cellCaret is not null || _hfCaret is not null || _shapeCaret is not null
            || affinity.Block != _caret.Block || affinity.Offset != _caret.Offset))
            _bodyCaretAffinity = null;
    }

    private BodyTextLine? ShapedBodyLineForCaret(int block, int offset)
    {
        var lines = _bodyTextLines.Where(item => item.Block == block).ToArray();
        if (_bodyCaretAffinity is { } affinity && affinity.Block == block && affinity.Offset == offset)
        {
            var preferred = lines.FirstOrDefault(item => item.Line.FirstTextSourceIndex == affinity.LineStart
                && BodyVisualEnd(item) == affinity.LineEnd
                && offset >= BodySourceLineStart(item) && offset <= BodySourceLineEnd(item));
            if (preferred is not null) return preferred;
            _bodyCaretAffinity = null; // Reflow changed this source line; do not reuse its affinity.
        }
        return lines.LastOrDefault(item => offset >= BodySourceLineStart(item) && offset <= BodySourceLineEnd(item));
    }

    private BodyCaretAffinity? CaptureBodyCaretAffinity()
    {
        ValidateBodyCaretAffinity();
        if (_laidOutWidth >= 0) _ = ShapedBodyLineForCaret(_caret.Block, _caret.Offset);
        return _bodyCaretAffinity;
    }

    private void SetBodyCaretFromHit(DocPosition position)
    {
        _caret = position;
        _bodyCaretAffinity = _pendingBodyHitAffinity is { } affinity
            && affinity.Block == position.Block && affinity.Offset == position.Offset ? affinity : null;
        _pendingBodyHitAffinity = null;
        _cellLiteralAffinity = _pendingCellLiteralAffinity;
        _pendingCellLiteralAffinity = null;
    }

    private bool TryGetShapedBodyLineEdge(int block, int offset, bool toStart,
        out int edge, out BodyCaretAffinity? affinity)
    {
        edge = 0; affinity = null;
        var item = ShapedBodyLineForCaret(block, offset);
        if (item is null) return false;
        var start = BodySourceLineStart(item); var end = BodySourceLineEnd(item);
        edge = toStart ? start : end;
        while (!toStart && edge > start && IsBodySoftLineBreak(item.Text[edge - 1])) edge--;
        affinity = new(block, edge, item.Line.FirstTextSourceIndex, BodyVisualEnd(item));
        return true;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        RetireTextInputMethodClient();
        ReleaseEmbeddedFonts();
        base.OnDetachedFromVisualTree(e);
    }
    private sealed record LiteralTextPiece(Run Source, int Start, int End, RunFormatting Formatting, LinkInfo? Link, int? CommentId);
    private readonly record struct BodySoftMetadata(string? Url, string? Anchor, string? Tooltip, int? CommentId);
    private sealed record PreparedLiteralLine(TextLine Line, double ExtraInset, double Width, double Height, BodyCaseLineBox? CaseBox = null);
    private sealed record BodyParagraphPlan(string Text, int[] Stops, List<LiteralTextPiece> Pieces, List<PreparedLiteralLine> Lines, TextRunCache ShapeCache, BodyCasePlan? CasePlan);
    private sealed record BodyTextLine(int Block, string Text, int[] Boundaries, TextLine Line,
        IReadOnlyList<LiteralTextPiece> Pieces, int AnchorIndex, double AnchorDistance, double AdvanceHeight, double ColumnInset, BodyCasePlan? CasePlan, BodyCaseLineBox? CaseBox = null);

    private void ClearBodyTextLines()
    {
        foreach (var item in _bodyTextLines) item.Line.Dispose();
        _bodyTextLines.Clear();
        foreach (var cache in _bodyTextRunCaches) cache.Dispose();
        _bodyTextRunCaches.Clear();
    }

    // Retain whole lines for multi-unit text elements and explicitly enabled optional shaping.
    // Ordinary omitted/off policy keeps the scalar compatibility path. Newly admitted plain
    // text must also pass the actual shared cluster contract before any plan is adopted.
    // Fields/objects, revision views, RTL, float wrapping, tabs and mixed tracking retain
    // their separate layout paths; this is not a general complex-document/RTL shaping claim.
    internal bool BodyUsesShapedLiteralText(Paragraph paragraph)
    {
        var text = paragraph.PlainText;
        var boundaries = StringInfo.ParseCombiningCharacters(text);
        var hasMultiUnitElement = HasMultiUnitLiteralTextElement(text, boundaries);
        var hasSmallCaps = paragraph.Runs.Any(run => ResolveRunFmt(run, paragraph).SmallCaps);
        if (text.Length == 0 || !HeaderFooterTextServicesAvailable() || paragraph.DropCap is not null || _wrapExclusions.Count > 0)
            return false;
        if (!hasMultiUnitElement && (paragraph.BlockContentControl is not null || paragraph.BlockCustomXml is not null
            || paragraph.Frame is not null || paragraph.LegacyTextBoxFrame is not null || paragraph.FrameHorizontalAlignment is not null
            || (paragraph.MarkFormatting is not null && !(hasSmallCaps && BodyCaseMarkHasSupportedTypography(paragraph))) || paragraph.MarkRevision != RevisionKind.None || paragraph.ParagraphFormatRevision is not null
            || paragraph.PreservedNumbering is not null || paragraph.SpanningFieldStart is not null
            || paragraph.SpanningFieldOwner is not null || paragraph.EndsSpanningField))
            return false;
        var pf = ResolveParagraphFmt(paragraph);
        if (pf.Rtl || ContainsUnsupportedBodyDirection(text) || pf.Alignment == ModelAlignment.Justify || _doc.Page.AutoHyphenation && !pf.SuppressAutoHyphens || text.Any(character =>
                character == '\t' || char.IsControl(character) && !IsBodySoftLineBreak(character)))
            return false;
        var index = 0;
        var sourcePosition = 0;
        RunFormatting? previousVisibleFormatting = null;
        BodySoftMetadata? previousVisibleMetadata = null;
        double? uniformTracking = null;
        var needsOptionalShaping = false;
        var ordinaryCase = false;
        foreach (var run in paragraph.Runs)
        {
            if (!IsUnicodeLiteralRun(run) || run.Control is not null || run.TableFormula is not null
                || run.CrossReference is not null || run.Citation is not null || run.Ruby is not null
                || run.PreservedDrawing is not null || run.SubDocument is not null
                || run.IsPageBreak || run.IsColumnBreak || run.Revision != RevisionKind.None
                || run.FormatRevision is not null || run.NestedRevision is not null || run.MoveRevisionId is not null)
                return false;
            if (ResolveRunDisplayProjection(paragraph, run, index++, -1, isTableCell: false).DisplayText != run.Text)
                return false;
            if (run.IsCommentReference)
            {
                // Comment commands/imports retain an explicit, textless source marker. Its
                // character style has no glyph, but its raw position must be a legal stop.
                if (run.Text.Length != 0 || run.CommentId is null
                    || run.HyperlinkUrl is not null || run.HyperlinkAnchor is not null || run.HyperlinkTooltip is not null
                    || sourcePosition != text.Length && Array.BinarySearch(boundaries, sourcePosition) < 0)
                    return false;
                continue;
            }
            var formatting = ResolveRunFmt(run, paragraph);
            var metadata = new BodySoftMetadata(run.HyperlinkUrl, run.HyperlinkAnchor, run.HyperlinkTooltip, run.CommentId);
            if (IsTextHiddenInCurrentView(formatting) || formatting.Rtl || formatting.VerticalAlign != VerticalAlign.Baseline
                || RunBaselinePositionPlanner.ResolveOffsetDip(formatting, PxPerPoint) != 0
                || formatting.CharacterBorder is not null || formatting.DoubleStrikethrough)
                return false;
            var tracking = RunCharacterSpacingPlanner.ResolveAdvanceDip(formatting, PxPerPoint);
            if (!hasMultiUnitElement)
            {
                ordinaryCase |= formatting.AllCaps || formatting.SmallCaps;
                if (run.EmbeddedObject is not null || tracking != 0
                    || formatting.SymbolFont is not null || formatting.CharacterScalePercent is not (0 or 100)
                    || formatting.TextEffects is { } effects && !(effects with { ContextualAlternates = null }).IsEmpty)
                    return false;
                if (run.Text.Length > 0)
                {
                    var optional = RunOptionalFontFeaturePlanner.Build(formatting, DefaultFontSizePt);
                    needsOptionalShaping |= optional.ContextualAlternates || optional.Kerning;
                }
            }
            if (run.Text.Length > 0)
            {
                if (uniformTracking is { } previousTracking && previousTracking != tracking) return false;
                uniformTracking = tracking;
                if (tracking != 0 && (formatting.Ligatures != LigatureMode.None || formatting.StylisticSet is not null)) return false;
            }
            if (run.Text.Length > 0)
            {
                if (sourcePosition > 0 && Array.BinarySearch(boundaries, sourcePosition) < 0
                    && (previousVisibleFormatting != formatting || previousVisibleMetadata != metadata))
                    return false; // An authored style/semantic change inside one grapheme needs its own policy.
                previousVisibleFormatting = formatting;
                previousVisibleMetadata = metadata;
                sourcePosition += run.Text.Length;
            }
        }
        if (!hasMultiUnitElement)
        {
            var casePlan = ordinaryCase ? BuildBodyCasePlan(paragraph, BuildBodyTextPieces(paragraph).Pieces) : null;
            if (casePlan is null && (ordinaryCase || !needsOptionalShaping)) return false;
        }
        // No individual source run is required to contain a complete scalar: equal rendering
        // styles are coalesced over the whole backing string, while pieces retain run identity.
        for (var offset = 0; offset < text.Length; offset++)
            if (char.IsHighSurrogate(text[offset]))
            {
                if (++offset >= text.Length || !char.IsLowSurrogate(text[offset])) return false;
            }
            else if (char.IsLowSurrogate(text[offset])) return false;
        if (uniformTracking.GetValueOrDefault() != 0)
        {
            var (_, spans) = BuildBodyTextPieces(paragraph);
            return TryCreateTrackedBodySource(text, spans, uniformTracking!.Value, out _);
        }
        return true;
    }

    private static bool HasMultiUnitLiteralTextElement(string text, int[] starts)
    {
        for (var index = 0; index < starts.Length; index++)
            if ((index + 1 < starts.Length ? starts[index + 1] : text.Length) - starts[index] > 1) return true;
        return false;
    }

    private static void DisposeBodyParagraphPlan(BodyParagraphPlan plan)
    {
        try { foreach (var item in plan.Lines) item.Line.Dispose(); }
        finally { plan.ShapeCache.Dispose(); }
    }

    private bool TryFormatShapedBodyParagraph(int block, Paragraph paragraph, double textWidth, double leftInset,
        out BodyParagraphPlan plan, double? columnStartY = null, int columnBreakBeforeLine = -1)
    {
        plan = null!;
        if (!BodyUsesShapedLiteralText(paragraph)) return false;
        var prepared = FormatShapedBodyParagraph(block, paragraph, textWidth, leftInset, columnStartY, columnBreakBeforeLine);
        bool supported;
        try
        {
            // Preserve the existing multi-unit route. New plain optional-feature admission has
            // no multi-grapheme interior-caret policy: reject its complete plan before placements,
            // pagination height or ownership changes. Measurement makes this same decision.
            var display = prepared.CasePlan?.Projection.VisualText ?? prepared.Text;
            var displayStops = prepared.CasePlan?.VisualStops ?? prepared.Stops;
            supported = prepared.CasePlan is null && HasMultiUnitLiteralTextElement(prepared.Text, prepared.Stops)
                || prepared.Lines.Count > 0 && LiteralClustersHaveSingleTextElements(display, displayStops, prepared.Lines);
        }
        catch { DisposeBodyParagraphPlan(prepared); throw; }
        if (!supported)
        {
            DisposeBodyParagraphPlan(prepared);
            return false;
        }
        plan = prepared;
        return true;
    }

    private static bool ContainsUnsupportedBodyDirection(string text)
    {
        for (var index = 0; index < text.Length;)
        {
            var codepoint = Codepoint.ReadAt(text.AsSpan(), index, out var count);
            if (codepoint.BiDiClass is BidiClass.RightToLeft or BidiClass.ArabicLetter or BidiClass.ArabicNumber
                or BidiClass.FirstStrongIsolate or BidiClass.LeftToRightEmbedding or BidiClass.LeftToRightIsolate
                or BidiClass.LeftToRightOverride or BidiClass.PopDirectionalFormat or BidiClass.PopDirectionalIsolate
                or BidiClass.RightToLeftEmbedding or BidiClass.RightToLeftIsolate or BidiClass.RightToLeftOverride)
                return true;
            index += Math.Max(1, count);
        }
        return false;
    }

    private BodyParagraphPlan FormatShapedBodyParagraph(int block, Paragraph paragraph, double textWidth, double leftInset,
        double? columnStartY = null, int columnBreakBeforeLine = -1)
    {
        var text = paragraph.PlainText;
        var stops = StringInfo.ParseCombiningCharacters(text).Append(text.Length).Distinct().ToArray();
        var (pieces, spans) = BuildBodyTextPieces(paragraph);
        var casePlan = BuildBodyCasePlan(paragraph, pieces);
        var visualText = casePlan?.Projection.VisualText ?? text;
        if (casePlan is not null) spans = BodyCaseTextSpans(casePlan);
        ITextSource source = new HeaderFooterTextSource(visualText, spans);
        var tracking = RunCharacterSpacingPlanner.ResolveAdvanceDip(pieces.First(piece => piece.End > piece.Start).Formatting, PxPerPoint);
        if (tracking != 0 && !TryCreateTrackedBodySource(visualText, spans, tracking, out source))
            throw new InvalidOperationException("The tracked body paragraph changed its shaping capability during layout.");
        var defaults = spans[0].Properties;
        var pf = ResolveBodyParagraphLayoutFormatting(block, paragraph);
        var available = Math.Max(60, textWidth - leftInset - (pf.IndentLeftPt + pf.IndentRightPt) * PxPerPoint);
        var formattingProperties = new GenericTextParagraphProperties(defaults,
            textAlignment: pf.Alignment switch
            {
                ModelAlignment.Center => global::Avalonia.Media.TextAlignment.Center,
                ModelAlignment.Right => global::Avalonia.Media.TextAlignment.Right,
                _ => global::Avalonia.Media.TextAlignment.Left,
            }, textWrapping: TextWrapping.Wrap);
        return FormatBodyTextLines(paragraph, text, stops, pieces, source, pf, available, formattingProperties, casePlan,
            columnStartY, columnBreakBeforeLine, leftInset + (pf.IndentLeftPt + pf.IndentRightPt) * PxPerPoint);
    }

    private (List<LiteralTextPiece> Pieces, List<(int Start, int End, TextRunProperties Properties)> Spans) BuildBodyTextPieces(Paragraph paragraph) =>
        BuildLiteralTextPieces(paragraph, run => ResolveRunFmt(run, paragraph));

    // Pieces and formatting have no body/cell address; each owner keeps its own placement graph.
    private (List<LiteralTextPiece> Pieces, List<(int Start, int End, TextRunProperties Properties)> Spans) BuildLiteralTextPieces(
        Paragraph paragraph, Func<Run, RunFormatting> resolveFormatting)
    {
        var pieces = new List<LiteralTextPiece>();
        var spans = new List<(int Start, int End, TextRunProperties Properties)>();
        RunFormatting? previous = null;
        var position = 0;
        foreach (var run in paragraph.Runs)
        {
            var formatting = resolveFormatting(run);
            var link = BodyHyperlink(run);
            var displayFormatting = BodyDisplayFormatting(formatting, link);
            var end = position + run.Text.Length;
            pieces.Add(new(run, position, end, formatting, link, run.CommentId));
            if (end > position)
            {
                if (previous == displayFormatting && spans.Count > 0)
                    spans[^1] = (spans[^1].Start, end, spans[^1].Properties);
                else
                    spans.Add((position, end, BodyTextProperties(displayFormatting)));
                previous = displayFormatting;
            }
            position = end;
        }
        return (pieces, spans);
    }

    private static LinkInfo? BodyHyperlink(Run run) =>
        run.HyperlinkUrl is { Length: > 0 } || run.HyperlinkAnchor is { Length: > 0 }
            ? new LinkInfo(run.HyperlinkUrl, run.HyperlinkAnchor, run.HyperlinkTooltip) : null;

    // Keep the model/base formatting in placements for caret formatting and subsequent edits.
    // The existing scalar painter applies this same local hyperlink display rule.
    private static RunFormatting BodyDisplayFormatting(RunFormatting formatting, LinkInfo? link) =>
        link is { HasTarget: true } ? formatting with
        {
            ColorHex = string.IsNullOrWhiteSpace(formatting.ColorHex) ? HyperlinkColorHex : formatting.ColorHex,
            Underline = true,
        } : formatting;

    private static LiteralTextPiece BodyPieceAtOffset(IReadOnlyList<LiteralTextPiece> pieces, int offset) =>
        pieces.FirstOrDefault(piece => offset >= piece.Start && offset < piece.End)
        ?? pieces.LastOrDefault(piece => !piece.Source.IsCommentReference) ?? pieces[^1];

    private static IEnumerable<(int Start, int End, T Value)> BodyMetadataRanges<T>(
        IReadOnlyList<LiteralTextPiece> pieces, Func<LiteralTextPiece, T?> valueFor) where T : struct
    {
        (int Start, int End, T Value)? pending = null;
        foreach (var piece in pieces)
        {
            if (piece.End <= piece.Start) continue;
            var value = valueFor(piece);
            if (pending is { } previous && value is { } next
                && previous.End == piece.Start && EqualityComparer<T>.Default.Equals(previous.Value, next))
            {
                pending = (previous.Start, piece.End, previous.Value);
                continue;
            }
            if (pending is { } completed) yield return completed;
            pending = value is { } current ? (piece.Start, piece.End, current) : null;
        }
        if (pending is { } last) yield return last;
    }

    private static bool ClipBodyMetadataToLine(BodyTextLine item, ref int start, ref int end)
    {
        var lineStart = BodySourceLineStart(item);
        var visualEnd = Math.Max(item.Line.FirstTextSourceIndex, BodyVisualEnd(item) - item.Line.NewLineLength);
        var visibleEnd = BodyVisualToSource(item.CasePlan, visualEnd, MappingAffinity.Backward);
        while (visibleEnd > lineStart && IsBodySoftLineBreak(item.Text[visibleEnd - 1])) visibleEnd--;
        start = Math.Max(start, lineStart);
        end = Math.Min(end, visibleEnd);
        return end > start;
    }

    private BodyParagraphPlan FormatBodyTextLines(Paragraph paragraph, string text, int[] stops, List<LiteralTextPiece> pieces,
        ITextSource source, ParagraphFormatting pf, double available, TextParagraphProperties formattingProperties, BodyCasePlan? casePlan,
        double? columnStartY = null, int columnBreakBeforeLine = -1, double columnInset = 0)
    {
        var lineMetrics = BodyLineMetrics(paragraph, pf);
        var scale = BodyNaturalLineHeightScale(paragraph, pf);
        var columnCursor = columnStartY ?? 0;
        var trialY = columnCursor;
        var useBands = _nativeColumnWidths is not null && columnStartY.HasValue;
        (double ExtraInset, double Width) WidthAt(int index)
        {
            var extra = index == 0 ? Math.Max(0, pf.FirstLineIndentPt * PxPerPoint)
                : Math.Max(0, -pf.FirstLineIndentPt * PxPerPoint);
            var bandWidth = useBands ? Math.Max(60, NativeColumnWidthAt(trialY) - columnInset) : available;
            return (extra, Math.Max(20, bandWidth - extra));
        }
        var formatted = FormatLiteralTextLines(source, formattingProperties,
            index =>
            {
                trialY = columnCursor;
                if (useBands && columnBreakBeforeLine > 0 && index == columnBreakBeforeLine
                    && trialY % _layoutTextAreaHeight > 0)
                    trialY = (Math.Floor(trialY / _layoutTextAreaHeight) + 1) * _layoutTextAreaHeight;
                return WidthAt(index);
            }, line => lineMetrics.Measure(line.Height, pf, scale).AdvanceHeight,
            casePlan is { HasSmallCaps: true } ? offset =>
            {
                var original = BodyCaseDefaultProperties(casePlan, pieces, offset);
                return new GenericTextParagraphProperties(formattingProperties.FlowDirection, formattingProperties.TextAlignment,
                    formattingProperties.FirstLineInParagraph, formattingProperties.AlwaysCollapsible, original,
                    formattingProperties.TextWrapping, formattingProperties.LineHeight, formattingProperties.Indent, formattingProperties.LetterSpacing);
            } : null,
            casePlan is { HasSmallCaps: true } ? line =>
            {
                var box = BodyCasePhysicalLineBox(paragraph, casePlan, pieces, line);
                return (MeasureBodyCaseAdvance(paragraph, pf, box.NaturalHeight), box);
            } : null,
            useBands ? (index, height) =>
            {
                // A line crossing a physical boundary cannot borrow the previous band again.
                trialY = PeekContentYAt(trialY, height);
                return WidthAt(index);
            } : null,
            useBands ? height => columnCursor = trialY + height : null);
        return new BodyParagraphPlan(text, stops, pieces, formatted.Lines, formatted.ShapeCache, casePlan);
    }

    private static (List<PreparedLiteralLine> Lines, TextRunCache ShapeCache) FormatLiteralTextLines(
        ITextSource source, TextParagraphProperties formattingProperties,
        Func<int, (double ExtraInset, double Width)> widthForLine, Func<TextLine, double> advanceForLine,
        Func<int, TextParagraphProperties>? propertiesForOffset = null,
        Func<TextLine, (double Advance, BodyCaseLineBox Box)>? measureCaseLine = null,
        Func<int, double, (double ExtraInset, double Width)>? widthForMeasuredLine = null,
        Action<double>? lineAccepted = null)
    {
        var prepared = new List<PreparedLiteralLine>();
        // Split lines borrow pre-wrap shaped runs: keep this cache until all lines are disposed.
        var shapeCache = new TextRunCache();
        try
        {
            var offset = 0;
            TextLine? previousLine = null;
            while (true)
            {
                var (extra, width) = widthForLine(prepared.Count);
                var line = TextFormatter.Current.FormatLine(source, offset, width, propertiesForOffset?.Invoke(offset) ?? formattingProperties, previousLine?.TextLineBreak, shapeCache);
                if (line is null) break;
                if (line.Length <= 0)
                {
                    line.Dispose();
                    throw new InvalidOperationException("The text formatter did not advance its UTF-16 source.");
                }
                double height;
                BodyCaseLineBox? caseBox = null;
                try
                {
                    while (true)
                    {
                        if (measureCaseLine is not null)
                        {
                            var measured = measureCaseLine(line); height = measured.Advance; caseBox = measured.Box;
                        }
                        else height = advanceForLine(line);
                        if (widthForMeasuredLine is null) break;
                        var adjusted = widthForMeasuredLine(prepared.Count, height);
                        if (Math.Abs(adjusted.Width - width) < .001 && Math.Abs(adjusted.ExtraInset - extra) < .001) break;
                        line.Dispose(); (extra, width) = adjusted;
                        line = TextFormatter.Current.FormatLine(source, offset, width,
                            propertiesForOffset?.Invoke(offset) ?? formattingProperties, previousLine?.TextLineBreak, shapeCache)
                            ?? throw new InvalidOperationException("The destination column lost its shaped text line.");
                    }
                }
                catch { line.Dispose(); throw; }
                prepared.Add(new(line, extra, width, height, caseBox));
                lineAccepted?.Invoke(height);
                offset += line.Length;
                previousLine = line;
                if (line.TextLineBreak?.TextEndOfLine is TextEndOfParagraph) break;
            }
            return (prepared, shapeCache);
        }
        catch
        {
            foreach (var item in prepared) item.Line.Dispose();
            shapeCache.Dispose();
            throw;
        }
    }

    private static bool LiteralClustersHaveSingleTextElements(string text, int[] stops, IReadOnlyList<PreparedLiteralLine> lines)
    {
        foreach (var item in lines)
        {
            if (!double.IsFinite(item.Height) || item.Height < 0) return false;
            var source = item.Line.FirstTextSourceIndex;
            var endOfLine = (int)Math.Min(text.Length, (long)source + item.Line.Length);
            // A wrapped line must begin and end at an authored text-element boundary.
            // Clipping the final EndOfParagraph carrier is safe; clipping a grapheme is not.
            if (source < 0 || item.Line.Length < 0 || source > text.Length
                || Array.BinarySearch(stops, source) < 0 || Array.BinarySearch(stops, endOfLine) < 0)
                return false;
            foreach (var run in item.Line.TextRuns)
            {
                if (run is ShapedTextRun shaped && shaped.ShapedBuffer.Length > 0)
                {
                    if ((shaped.BidiLevel & 1) != 0 || shaped.ShapedBuffer.Any(glyph => glyph.GlyphAdvance < 0
                        || !double.IsFinite(glyph.GlyphAdvance) || !double.IsFinite(glyph.GlyphOffset.X) || !double.IsFinite(glyph.GlyphOffset.Y)))
                        return false;
                    var clusters = shaped.ShapedBuffer.Select(glyph => glyph.GlyphCluster).Distinct().Order().ToArray();
                    var first = clusters[0];
                    for (var index = 0; index < clusters.Length; index++)
                    {
                        // Interpret immutable public cluster coordinates; never rewrite their values.
                        var start = source + clusters[index] - first;
                        var end = index + 1 < clusters.Length ? source + clusters[index + 1] - first : source + run.Length;
                        var from = Array.BinarySearch(stops, start);
                        var to = Array.BinarySearch(stops, end);
                        // Count every grapheme intersected by [start, end), including a
                        // leading partial grapheme. Do not ceil-round its start away.
                        from = from >= 0 ? from : ~from - 1;
                        to = to >= 0 ? to : ~to;
                        if (start < source || end > endOfLine || end <= start
                            || from < 0 || to >= stops.Length || to - from != 1) return false;
                    }
                }
                source += run.Length;
            }
        }
        return true;
    }

    private sealed record TrackedBodyRun(int Start, string Text, GlyphTypeface Typeface, double Size,
        sbyte BidiLevel, TextRunProperties Properties, GlyphInfo[] Glyphs);

    private readonly record struct TrackedBodySpacingSpan(int Start, int End, double Advance);

    private sealed class TrackedBodyTextSource(ITextSource original, IReadOnlyList<TrackedBodyRun> runs) : ITextSource
    {
        public TextRun? GetTextRun(int textSourceIndex)
        {
            var run = runs.FirstOrDefault(item => textSourceIndex >= item.Start && textSourceIndex < item.Start + item.Text.Length);
            if (run is null) return original.GetTextRun(textSourceIndex);
            var start = textSourceIndex - run.Start;
            var glyphs = run.Glyphs.Where(glyph => glyph.GlyphCluster >= start).ToArray();
            if (glyphs.Length > 0 && glyphs[0].GlyphCluster != start)
                throw new InvalidOperationException("The formatter requested an internal tracked glyph-cluster boundary.");
            var buffer = new ShapedBuffer(run.Text.AsMemory(start), glyphs.Length, run.Typeface, run.Size, run.BidiLevel);
            for (var index = 0; index < glyphs.Length; index++)
                buffer[index] = new GlyphInfo(glyphs[index].GlyphIndex, glyphs[index].GlyphCluster - start,
                    glyphs[index].GlyphAdvance, glyphs[index].GlyphOffset);
            return new ShapedTextRun(buffer, run.Properties);
        }
    }

    // Shape whole spans first, including real font fallback. Tracking changes advance only after a
    // complete text element; it never asks the shaper to shape isolated characters/graphemes.
    private bool TryCreateTrackedBodySource(string text,
        List<(int Start, int End, TextRunProperties Properties)> spans, double tracking, out ITextSource source)
        => TryCreateTrackedBodySource(text, spans,
            [new TrackedBodySpacingSpan(0, text.Length, tracking)], out source);

    private bool TryCreateTrackedBodySource(string text,
        List<(int Start, int End, TextRunProperties Properties)> spans,
        IReadOnlyList<TrackedBodySpacingSpan> trackingSpans, out ITextSource source)
    {
        var original = new HeaderFooterTextSource(text, spans);
        source = original;
        using var untracked = new TextLayout(original, new GenericTextParagraphProperties(spans[0].Properties, textWrapping: TextWrapping.NoWrap));
        var runs = new List<TrackedBodyRun>();
        var stops = StringInfo.ParseCombiningCharacters(text).Append(text.Length).ToArray();
        foreach (var line in untracked.TextLines)
        {
            var position = line.FirstTextSourceIndex;
            foreach (var run in line.TextRuns)
            {
                if (run is ShapedTextRun shaped)
                {
                    var glyphs = shaped.ShapedBuffer.ToArray();
                    if (glyphs.Any(glyph => glyph.GlyphAdvance < 0)) return false;
                    var origin = glyphs.Length > 0 ? glyphs[0].GlyphCluster : 0;
                    for (var index = 0; index < glyphs.Length; index++)
                        glyphs[index] = new GlyphInfo(glyphs[index].GlyphIndex, glyphs[index].GlyphCluster - origin,
                            glyphs[index].GlyphAdvance, glyphs[index].GlyphOffset);
                    var clusters = glyphs.Select(glyph => glyph.GlyphCluster).Distinct().Append(run.Length).ToArray();
                    for (var index = 0; index + 1 < clusters.Length; index++)
                        if (stops.Count(stop => stop >= position + clusters[index] && stop < position + clusters[index + 1]) > 1)
                            return false; // A multi-element ligature needs its own authored tracking/caret policy.
                    runs.Add(new(position, shaped.Text.ToString(), shaped.ShapedBuffer.GlyphTypeface,
                        shaped.ShapedBuffer.FontRenderingEmSize, shaped.BidiLevel, shaped.Properties, glyphs));
                }
                position += run.Length;
            }
        }
        var orderedTrackingSpans = trackingSpans.Where(span => span.End > span.Start)
            .OrderBy(span => span.Start).ToArray();
        var trackingSpanIndex = 0;
        for (var element = 0; element + 1 < stops.Length; element++)
        {
            var start = stops[element]; var end = stops[element + 1];
            while (trackingSpanIndex < orderedTrackingSpans.Length
                && orderedTrackingSpans[trackingSpanIndex].End <= start)
                trackingSpanIndex++;
            if (!RunCharacterSpacingPlanner.IsSpacedElement(text[start..end])) continue;
            if (trackingSpanIndex >= orderedTrackingSpans.Length
                || orderedTrackingSpans[trackingSpanIndex].Start >= end) return false;
            var elementTracking = orderedTrackingSpans[trackingSpanIndex].Advance;
            var coveredTo = start;
            for (var index = trackingSpanIndex; index < orderedTrackingSpans.Length
                && orderedTrackingSpans[index].Start < end; index++)
            {
                var span = orderedTrackingSpans[index];
                if (span.End <= start) continue;
                if (span.Advance != elementTracking || span.Start > coveredTo) return false;
                coveredTo = Math.Max(coveredTo, Math.Min(end, span.End));
            }
            if (coveredTo < end) return false;
            if (elementTracking == 0) continue;
            var glyphs = runs.SelectMany(run => run.Glyphs.Select((glyph, index) => (Run: run, Index: index, Source: run.Start + glyph.GlyphCluster)))
                .Where(glyph => glyph.Source >= start && glyph.Source < end).ToArray();
            if (glyphs.Length == 0) continue;
            var before = glyphs.Select(glyph => glyph.Run.Glyphs[glyph.Index]).ToArray();
            var advances = before.Select(glyph => glyph.GlyphAdvance).ToArray();
            if (elementTracking >= 0) advances[^1] += elementTracking;
            else
            {
                var remaining = Math.Min(-elementTracking, advances.Sum());
                for (var index = advances.Length - 1; index >= 0 && remaining > 0; index--)
                {
                    var removed = Math.Min(remaining, advances[index]);
                    advances[index] -= removed; remaining -= removed;
                }
            }
            double originalPosition = 0, trackedPosition = 0;
            for (var index = 0; index < glyphs.Length; index++)
            {
                var glyph = before[index];
                // Condensing a base must not drag a following zero-advance mark inside the
                // same grapheme. Compensate its offset for any removed preceding advance.
                var offset = new Vector(glyph.GlyphOffset.X + originalPosition - trackedPosition, glyph.GlyphOffset.Y);
                glyphs[index].Run.Glyphs[glyphs[index].Index] = new GlyphInfo(glyph.GlyphIndex, glyph.GlyphCluster, advances[index], offset);
                originalPosition += glyph.GlyphAdvance; trackedPosition += advances[index];
            }
        }
        source = new TrackedBodyTextSource(original, runs);
        return true;
    }

    private bool TryLayoutShapedLiteralBody(int block, Paragraph paragraph, double textWidth, double leftInset, string? marker)
    {
        var originalY = _layoutContentY;
        var pf = ResolveBodyParagraphLayoutFormatting(block, paragraph);
        var startY = originalY + pf.SpaceBeforePt * PxPerPoint;
        if (!TryFormatShapedBodyParagraph(block, paragraph, textWidth, leftInset, out var plan,
            _nativeColumnWidths is null ? null : startY)) return false;
        var cached = false;
        var text = plan.Text;
        var stops = plan.Stops;
        var pieces = plan.Pieces;
        var prepared = plan.Lines;
        bool Reformat(int breakBefore = -1)
        {
            if (!TryFormatShapedBodyParagraph(block, paragraph, textWidth, leftInset, out var replacement,
                _layoutContentY, breakBefore)) return false;
            DisposeBodyParagraphPlan(plan); plan = replacement;
            prepared = plan.Lines; pieces = plan.Pieces;
            return true;
        }
        try
        {
            _layoutContentY += pf.SpaceBeforePt * PxPerPoint;
            var keep = DocumentParagraphPaginationPlanner.ShouldKeepParagraphTogether(pf);
            var keepNext = pf.KeepWithNext && !BodyKeepHandled(block);
            if (keep || keepNext)
            {
                var follow = keepNext ? MeasureKeepWithNextFollowOnHeight(block, textWidth) : 0;
                ReserveCompleteParagraph(prepared.Sum(item => item.Height) + (keepNext ? pf.SpaceAfterPt * PxPerPoint + follow : 0));
            }
            if (_nativeColumnWidths is not null && _layoutContentY != startY && !Reformat())
            { DisposeBodyParagraphPlan(plan); _layoutContentY = originalY; return false; }
            var beforeWidowY = _layoutContentY;
            var widowBreak = !keep && !keepNext && DocumentParagraphPaginationPlanner.IsWidowControlEffective(pf)
                ? PlanWidowOrphanBreak(prepared.Select(item => item.Height).ToArray()) : -1;
            if (_nativeColumnWidths is not null && _layoutContentY != beforeWidowY && !Reformat())
            { DisposeBodyParagraphPlan(plan); _layoutContentY = originalY; return false; }
            if (_nativeColumnWidths is not null && widowBreak >= 0)
            {
                while (true)
                {
                    if (widowBreak < DocumentParagraphPaginationPlanner.WordWidowOrphanMinimumLines)
                    {
                        AdvanceToNextColumnSlot(); widowBreak = -1;
                        if (!Reformat()) { DisposeBodyParagraphPlan(plan); _layoutContentY = originalY; return false; }
                        break;
                    }
                    if (!Reformat(widowBreak))
                    { DisposeBodyParagraphPlan(plan); _layoutContentY = originalY; return false; }
                    if (prepared.Count - widowBreak >= DocumentParagraphPaginationPlanner.WordWidowOrphanMinimumLines) break;
                    widowBreak--;
                }
            }
            _bodyTextRunCaches.Add(plan.ShapeCache); cached = true;
            for (var lineIndex = 0; lineIndex < prepared.Count; lineIndex++)
            {
                var item = prepared[lineIndex];
                BreakForWidowOrphanPlan(lineIndex, widowBreak);
                var contentY = ReserveContentY(item.Height);
                var y = ContentYToPageSpaceY(contentY);
                var x = ColumnLeftFor(contentY) + leftInset + pf.IndentLeftPt * PxPerPoint + item.ExtraInset;
                var line = item.Line;
                var display = plan.CasePlan?.Projection.VisualText ?? text;
                var displayStops = plan.CasePlan?.VisualStops ?? stops;
                var visualStart = Math.Min(display.Length, line.FirstTextSourceIndex);
                var visualEnd = Math.Min(display.Length, line.FirstTextSourceIndex + line.Length);
                var start = BodyVisualToSource(plan.CasePlan, visualStart, MappingAffinity.Backward);
                var visibleEnd = BodyVisualToSource(plan.CasePlan, Math.Max(visualStart, visualEnd - line.NewLineLength), MappingAffinity.Forward);
                // Explicit source controls may be reported through TextLineBreak rather than
                // NewLineLength. They own raw offsets, but never a drawable glyph or extra width.
                while (visibleEnd > start && IsBodySoftLineBreak(text[visibleEnd - 1])) visibleEnd--;
                var anchorIndex = _placed.Count;
                var startDistance = BodyInsertionDistance(line, displayStops, visualStart);
                var firstStop = Array.BinarySearch(stops, start);
                firstStop = firstStop >= 0 ? firstStop : ~firstStop;
                for (var stopIndex = firstStop; stopIndex < stops.Length && stops[stopIndex] <= visibleEnd; stopIndex++)
                {
                    var stop = stops[stopIndex];
                    var next = stopIndex + 1 < stops.Length ? stops[stopIndex + 1] : text.Length;
                    var length = Math.Max(0, Math.Min(visibleEnd, next) - stop);
                    var visualStop = Math.Clamp(BodySourceToVisual(plan.CasePlan, stop, MappingAffinity.Forward), visualStart, visualEnd);
                    var distance = BodyInsertionDistance(line, displayStops, visualStop);
                    var nextVisual = Math.Clamp(BodySourceToVisual(plan.CasePlan, stop + length, MappingAffinity.Forward), visualStart, visualEnd);
                    var advance = length > 0 ? BodyInsertionDistance(line, displayStops, nextVisual) - distance : 0;
                    var piece = BodyPieceAtOffset(pieces, stop);
                    _placed.Add(new PlacedChar(block, stop, x + distance, y, Math.Max(0, advance), item.Height,
                        piece.Formatting, length > 0 ? text[stop] : '\0', Sentinel: length == 0,
                        CommentId: length > 0 ? piece.CommentId : null, Link: length > 0 ? piece.Link : null,
                        ShapedText: text.Substring(stop, length)));
                }
                if (_placed.Count == anchorIndex)
                    _placed.Add(new PlacedChar(block, start, x + startDistance, y, 0, item.Height,
                        BodyPieceAtOffset(pieces, start).Formatting, '\0', Sentinel: true, ShapedText: ""));
                _bodyTextLines.Add(new(block, text, stops, line, pieces, anchorIndex, startDistance, item.Height,
                    leftInset + pf.IndentLeftPt * PxPerPoint + item.ExtraInset, plan.CasePlan, item.CaseBox));
                if (ParagraphDecorationVisualPlanner.HasInk(pf))
                    _paragraphDecorations.Add(new(new Rect(x - 2, y, item.Width + 4, item.Height), pf, paragraph, block, 0));
                if (lineIndex == 0 && marker is not null)
                {
                    var fmt = pieces.First(piece => !piece.Source.IsCommentReference).Formatting;
                    var markerWidth = Build(marker, fmt).WidthIncludingTrailingWhitespace;
                    var markerOffset = DocumentBodyParagraphLayoutPlanner.MarkerOffsetFromTextPt(
                        ResolveParagraphFmt(paragraph), markerWidth / PxPerPoint, 6 / PxPerPoint) * PxPerPoint;
                    _markers.Add(new(x + markerOffset, y, marker, fmt, paragraph, ListMarkerOwnerKind.ShapedBody));
                }
                _layoutContentY = contentY + item.Height;
            }
            AdvanceAfterParagraphSpacing(pf.SpaceAfterPt * PxPerPoint);
            return true;
        }
        catch
        {
            // Do not leave the formatter's shaped buffers alive on a failed layout.
            foreach (var item in prepared)
                if (!_bodyTextLines.Any(owned => ReferenceEquals(owned.Line, item.Line))) item.Line.Dispose();
            if (!cached) plan.ShapeCache.Dispose();
            throw;
        }
    }

    private bool TryMeasureShapedBodyFollowOn(int block, double textWidth, out double height)
    {
        height = 0;
        if (block + 1 >= _doc.Blocks.Count || _doc.Blocks[block + 1] is not Paragraph paragraph
            || !TryFormatShapedBodyParagraph(block + 1, paragraph, textWidth, 0, out var plan)) return false;
        try
        {
            var pf = ResolveBodyParagraphLayoutFormatting(block + 1, paragraph);
            var count = DocumentParagraphPaginationPlanner.ShouldKeepParagraphTogether(pf) ? plan.Lines.Count
                : DocumentParagraphPaginationPlanner.IsWidowControlEffective(pf)
                    ? plan.Lines.Count <= DocumentParagraphPaginationPlanner.WordWidowOrphanMinimumLines + 1
                        ? plan.Lines.Count : DocumentParagraphPaginationPlanner.WordWidowOrphanMinimumLines
                    : 1;
            height = pf.SpaceBeforePt * PxPerPoint + plan.Lines.Take(count).Sum(item => item.Height);
            return true;
        }
        finally
        {
            DisposeBodyParagraphPlan(plan);
        }
    }

    private GenericTextRunProperties BodyTextProperties(RunFormatting formatting, RunFormatting? logicalFormatting = null)
    {
        var original = HeaderFooterRunProperties(logicalFormatting ?? formatting);
        var decorations = new TextDecorationCollection();
        if (formatting.Underline) foreach (var decoration in TextDecorations.Underline) decorations.Add(decoration);
        if (formatting.Strikethrough) foreach (var decoration in TextDecorations.Strikethrough) decorations.Add(decoration);
        return new GenericTextRunProperties(original.Typeface, logicalFormatting is null ? original.FontRenderingEmSize : FontSizePx(formatting),
            textDecorations: decorations.Count > 0 ? decorations : null,
            foregroundBrush: original.ForegroundBrush, cultureInfo: original.CultureInfo, fontFeatures: original.FontFeatures);
    }

    private static double BodyInsertionDistance(TextLine line, int[] boundaries, int offset) =>
        LiteralInsertionDistance(line, boundaries, offset);

    private static double LiteralInsertionDistance(TextLine line, int[] boundaries, int offset)
    {
        var hit = new CharacterHit(offset);
        if (offset > line.FirstTextSourceIndex)
        {
            var index = Array.BinarySearch(boundaries, offset - 1);
            index = index >= 0 ? index : ~index - 1;
            var start = boundaries[Math.Max(0, index)];
            hit = new CharacterHit(start, offset - start);
        }
        return line.GetDistanceFromCharacterHit(hit);
    }

    private Point BodyTextOrigin(BodyTextLine item)
    {
        // Existing pagination, vertical alignment and view-depth projection move the source
        // placements. Follow that exact anchor rather than maintaining a second page transform.
        var anchor = _placed[item.AnchorIndex];
        return new Point(anchor.X - item.AnchorDistance, anchor.Y);
    }

    private void DrawShapedBodyText(DrawingContext context, IEnumerable<BodyTextLine> lines)
    {
        var selection = NormalizedSelection();
        foreach (var item in lines)
        {
            var origin = BodyTextOrigin(item);
            foreach (var piece in item.Pieces)
            {
                var background = RunDecorationVisualPlanner.Build(piece.Formatting, PxPerPoint).BackgroundColorHex;
                if (background is null) continue;
                foreach (var bounds in BodySourceBounds(item, piece.Start, piece.End))
                    context.FillRectangle(BrushFor(background), bounds);
            }
            if (selection is { } range && item.Block >= range.Start.Block && item.Block <= range.End.Block)
            {
                var start = item.Block == range.Start.Block ? range.Start.Offset : 0;
                var end = item.Block == range.End.Block ? range.End.Offset : item.Text.Length;
                foreach (var bounds in BodySourceBounds(item, start, end))
                    if (bounds.Width > 0) context.FillRectangle(SelectionBrush, bounds);
            }
            if (CurrentReviewDisplayPolicy.ShouldHighlightComments)
                foreach (var commentRange in BodyMetadataRanges<int>(item.Pieces, static piece => piece.CommentId))
                {
                    var start = commentRange.Start; var end = commentRange.End;
                    if (!ClipBodyMetadataToLine(item, ref start, ref end)) continue;
                    var left = BodySourceDistance(item, start);
                    var right = BodySourceDistance(item, end);
                    if (right <= left) continue;
                    var tint = IsCommentResolved(commentRange.Value) ? ResolvedCommentTintBrush : CommentTintBrush;
                    context.FillRectangle(tint, new Rect(origin.X + left, origin.Y, right - left, item.AdvanceHeight));
                }
            item.Line.Draw(context, BodyGlyphOrigin(item));
        }
    }

    private void DrawShapedBodyProofing(DrawingContext context)
    {
        var proofing = BuildProofingOffsetSet();
        foreach (var placed in _placed)
        {
            if (placed.ShapedText is not { Length: > 0 } text) continue;
            for (var index = placed.Offset; index < placed.Offset + text.Length; index++)
                if (proofing.TryGetValue((placed.Block, index), out var kind))
                {
                    if (kind == ProofingDiagnosticKind.Grammar) DrawGrammarUnderline(context, placed);
                    else DrawProofingSquiggle(context, placed);
                    break;
                }
        }
    }

    private bool TryGetShapedBodyCaret(out Rect rect)
    {
        rect = default;
        if (_cellCaret is not null || _hfCaret is not null || _shapeCaret is not null) return false;
        var item = ShapedBodyLineForCaret(_caret.Block, _caret.Offset);
        if (item is null) return false;
        var origin = BodyTextOrigin(item);
        rect = new Rect(origin.X + BodySourceDistance(item, _caret.Offset),
            origin.Y, 1.5, BodyNaturalTextHeight(item));
        return true;
    }

    private bool TryGetShapedBodyVerticalPoint(int direction, Rect caret, out Point point)
    {
        point = default;
        if (_cellCaret is not null || _hfCaret is not null || _shapeCaret is not null) return false;
        var current = ShapedBodyLineForCaret(_caret.Block, _caret.Offset);
        if (current is null) return false;
        var currentOrigin = BodyTextOrigin(current);
        var index = _bodyTextLines.IndexOf(current) + Math.Sign(direction);
        if (index >= 0 && index < _bodyTextLines.Count && _bodyTextLines[index].Block == current.Block)
        {
            var adjacent = _bodyTextLines[index];
            var origin = BodyTextOrigin(adjacent);
            var columnDelta = origin.X - adjacent.ColumnInset - (currentOrigin.X - current.ColumnInset);
            point = new Point(caret.X + columnDelta, origin.Y + adjacent.AdvanceHeight / 2);
        }
        else
            point = new Point(caret.X, currentOrigin.Y + (direction > 0
                ? current.AdvanceHeight + caret.Height / 2 : -caret.Height / 2));
        return true;
    }

    private bool TryHitShapedBodyText(Point point, out DocPosition position)
    {
        position = _caret;
        BodyTextLine? best = null;
        var bestScore = double.PositiveInfinity;
        foreach (var item in _bodyTextLines)
        {
            var origin = BodyTextOrigin(item);
            var page = RenderedPageIndexForPoint(origin.X, origin.Y);
            if (_surfacePlan.UsesProjectedPageFlow && RenderedPageIndexForPoint(point.X, point.Y) != page) continue;
            if (ColumnIndexForRenderedX(point.X, page) != ColumnIndexForRenderedX(origin.X, page)) continue;
            var dy = Math.Abs(point.Y - origin.Y - item.AdvanceHeight / 2);
            var dx = point.X < origin.X ? origin.X - point.X : Math.Max(0, point.X - origin.X - item.Line.WidthIncludingTrailingWhitespace);
            var score = dy * 1000 + dx;
            if (score < bestScore) { best = item; bestScore = score; }
        }
        if (best is null) return false;
        // A nearby conventional paragraph/cell still owns its own pointer band.
        var bestOrigin = BodyTextOrigin(best);
        if (point.Y < bestOrigin.Y || point.Y > bestOrigin.Y + best.AdvanceHeight) return false;
        var offset = Math.Clamp(BodySourceHit(best, point.X - bestOrigin.X), 0, best.Text.Length);
        var boundary = Array.BinarySearch(best.Boundaries, offset);
        if (boundary < 0) offset = best.Boundaries[Math.Max(0, ~boundary - 1)];
        position = new DocPosition(best.Block, offset);
        _pendingBodyHitAffinity = new(best.Block, offset, best.Line.FirstTextSourceIndex,
            BodyVisualEnd(best));
        _cellCaret = null;
        return true;
    }

    // Start/Text use retained visual coordinates, as do captured decoration owners.
    // Canonical source formatting is resolved only after mapping Start back to semantic text.
    private sealed record BodyPdfSpan(int Start, string Text, double X, double Width, string? FontFamily,
        double BaselineFromLineTopDip, PdfShapedText? Shaping = null, double? EmSizeDip = null);
    private IEnumerable<BodyPdfSpan> BodyPdfSpans(BodyTextLine item)
    {
        if (item.Pieces.Any(piece => piece.End > piece.Start && RunCharacterSpacingPlanner.ResolveAdvanceDip(piece.Formatting, PxPerPoint) != 0))
        {
            var first = item.Line.FirstTextSourceIndex;
            var end = BodyVisualEnd(item);
            var visualText = BodyVisualText(item); var visualStops = BodyVisualStops(item);
            for (var index = 0; index + 1 < visualStops.Length; index++)
            {
                var start = visualStops[index]; var next = visualStops[index + 1];
                if (start < first || next > end) continue;
                var text = visualText[start..next];
                if (text.All(IsBodySoftLineBreak)) continue;
                var x = BodyInsertionDistance(item.Line, visualStops, start);
                var width = Math.Max(0, BodyInsertionDistance(item.Line, visualStops, next) - x);
                var source = first;
                string? family = null;
                double? em = null;
                foreach (var run in item.Line.TextRuns)
                {
                    if (run is ShapedTextRun shaped && start >= source && start < source + run.Length)
                    {
                        family = PdfFamilyForSelectedGlyphs(
                            BodyPieceAtOffset(item.Pieces, BodyVisualToSource(item.CasePlan, start, MappingAffinity.Backward)).Formatting.FontFamily,
                            shaped.ShapedBuffer.GlyphTypeface);
                        em = shaped.GlyphRun.FontRenderingEmSize;
                        break;
                    }
                    source += run.Length;
                }
                yield return new(start, text, x, width, family, BodyTextBaseline(item), EmSizeDip: em);
            }
            yield break;
        }
        var position = item.Line.FirstTextSourceIndex;
        var distance = item.Line.Start;
        foreach (var run in item.Line.TextRuns)
        {
            if (run is ShapedTextRun shaped)
            {
                var formatting = BodyPieceAtOffset(item.Pieces, BodyVisualToSource(item.CasePlan, position, MappingAffinity.Forward)).Formatting;
                yield return new(position, shaped.Text.ToString(), distance, shaped.Size.Width,
                    PdfFamilyForSelectedGlyphs(formatting.FontFamily, shaped.ShapedBuffer.GlyphTypeface, retainUnembeddedName: true), BodyTextBaseline(item), EmSizeDip: shaped.GlyphRun.FontRenderingEmSize);
                distance += shaped.Size.Width;
            }
            position += run.Length;
        }
    }

    private IEnumerable<BodyPdfSpan> BodyPdfSpansForSave(BodyTextLine item, ShapedPdfExportSource fonts)
    {
        var position = item.Line.FirstTextSourceIndex;
        var distance = item.Line.Start;
        BodyPdfSpan[]? legacy = null;
        foreach (var run in item.Line.TextRuns)
        {
            if (run is ShapedTextRun shaped)
            {
                var formatting = BodyPieceAtOffset(item.Pieces, BodyVisualToSource(item.CasePlan, position, MappingAffinity.Forward)).Formatting;
                var face = DocumentEmbeddedFontScope.Face(formatting.Bold, formatting.Italic);
                if (fonts.TryCapture(shaped, face, out var key, out var shaping))
                    yield return new(position, shaped.Text.ToString(), distance, shaped.Size.Width,
                        key, BodyTextBaseline(item), shaping, shaped.GlyphRun.FontRenderingEmSize);
                else
                {
                    legacy ??= BodyPdfSpans(item).ToArray();
                    foreach (var span in legacy.Where(span => span.Start >= position && span.Start < position + run.Length))
                        yield return span;
                }
                distance += shaped.Size.Width;
            }
            position += run.Length;
        }
    }

    private void AppendShapedBodyPdfText(List<List<PdfDrawOp>> pages, List<List<PdfLinkOverlay>> pageLinkOverlays,
        double pageHeightPt, ShapedPdfExportSource? shapedFonts, IEnumerable<BodyTextLine> lines)
    {
        foreach (var item in lines)
        {
            var origin = BodyTextOrigin(item);
            var page = PageIndexFromPageSpaceY(origin.Y + 0.01);
            if (page < 0) continue;
            var spans = (shapedFonts is null ? BodyPdfSpans(item) : BodyPdfSpansForSave(item, shapedFonts)).ToArray();
            Dictionary<int, ImmutableArray<BodyPdfPaintedStroke>> afterSpan = [];
            if (item.Pieces.Any(piece =>
                {
                    var display = BodyDisplayFormatting(piece.Formatting, piece.Link);
                    return display.Underline || display.Strikethrough;
                }))
            {
                // Validate and copy the whole retained line before adding any of its ops.
                // An unsupported drawing must fail before the PDF writer touches its target;
                // retaining guessed or partial decorations would silently change the content.
                if (!TryCopyBodyPdfDecorations(item, BodyGlyphOrigin(item), out var owners, out var unsupported))
                    throw new NotSupportedException($"Shaped body PDF decorations cannot be preserved: {unsupported}");
                if (!TryAssociateBodyPdfDecorations(spans, owners, out afterSpan))
                    throw new NotSupportedException("Shaped body PDF text and retained decoration ownership do not agree.");
            }
            while (pages.Count <= page) pages.Add([]);
            for (var spanIndex = 0; spanIndex < spans.Length; spanIndex++)
            {
                var span = spans[spanIndex];
                var x = origin.X + span.X;
                var sourceOffset = BodyVisualToSource(item.CasePlan, span.Start, MappingAffinity.Forward);
                var text = span.Text;
                var piece = BodyPieceAtOffset(item.Pieces, sourceOffset);
                var formatting = BodyDisplayFormatting(piece.Formatting, piece.Link);
                var size = span.EmSizeDip is { } em ? em / PxPerPoint : formatting.FontSizePt ?? DefaultFontSizePt;
                var face = (formatting.Bold, formatting.Italic) switch
                {
                    (true, true) => PdfFontFace.BoldItalic, (true, false) => PdfFontFace.Bold,
                    (false, true) => PdfFontFace.Italic, _ => PdfFontFace.Regular,
                };
                // Ordinary content/XPS carriers retain their existing text representation. PDF Save
                // can additionally transport the actual run's owned glyph/cluster snapshot.
                var xPt = Math.Max(0, (x - _contentLeft) / PxPerPoint + _doc.Page.MarginLeftPt);
                var yPt = pageHeightPt - (origin.Y - _surfacePlan.PageTopDip(page)) / PxPerPoint;
                var widthPt = span.Width / PxPerPoint;
                var decoration = RunDecorationVisualPlanner.Build(formatting, PxPerPoint);
                if (decoration.BackgroundColorHex is { } background)
                    pages[page].Add(new PdfFillRect(xPt, yPt - BodyNaturalTextHeight(item) / PxPerPoint,
                        widthPt, BodyNaturalTextHeight(item) / PxPerPoint, ParseColor(background)));
                // BodyTextProperties uses BaselineAlignment.Baseline: TextLine.Draw aligns
                // every accepted run at the line's measured baseline, including mixed sizes
                // and fallback faces. Keep the existing line-top origin for bounds/decorations.
                pages[page].Add(new PdfText(xPt,
                    yPt - span.BaselineFromLineTopDip / PxPerPoint,
                    size, face, ParseColor(formatting.ColorHex), text, span.FontFamily) { Shaping = span.Shaping });
                // A tracked source run can own multiple PDF spans. Paint its actual strokes
                // only after its last glyph span, before the next retained run's glyphs.
                if (afterSpan.TryGetValue(spanIndex, out var strokes))
                    foreach (var stroke in strokes)
                        pages[page].Add(new PdfLine(
                            (stroke.Left - _surfacePlan.RenderedPageLeftDip(page)) / PxPerPoint,
                            pageHeightPt - (stroke.Y - _surfacePlan.PageTopDip(page)) / PxPerPoint,
                            (stroke.Right - _surfacePlan.RenderedPageLeftDip(page)) / PxPerPoint,
                            pageHeightPt - (stroke.Y - _surfacePlan.PageTopDip(page)) / PxPerPoint,
                            stroke.Color, stroke.Thickness / PxPerPoint));
            }
            // Shaping can coalesce adjacent links with identical display formatting. Their
            // semantic targets/ScreenTips remain independent of those painted font spans.
            foreach (var range in BodyMetadataRanges<LinkInfo>(item.Pieces, static piece => piece.Link))
            {
                var start = range.Start; var end = range.End;
                if (!ClipBodyMetadataToLine(item, ref start, ref end)) continue;
                var left = BodySourceDistance(item, start);
                var right = BodySourceDistance(item, end);
                if (right <= left) continue;
                while (pageLinkOverlays.Count <= page) pageLinkOverlays.Add([]);
                var link = range.Value;
                pageLinkOverlays[page].Add(new PdfLinkOverlay(
                    Math.Max(0, (origin.X + left - _contentLeft) / PxPerPoint + _doc.Page.MarginLeftPt),
                    Math.Max(0, (origin.Y - _surfacePlan.PageTopDip(page)) / PxPerPoint),
                    (right - left) / PxPerPoint, item.AdvanceHeight / PxPerPoint,
                    link.IsExternal ? link.Url : null, link.Tooltip,
                    link.IsInternal ? link.Anchor?.TrimStart('#').Trim() : null));
            }
        }
    }
}
