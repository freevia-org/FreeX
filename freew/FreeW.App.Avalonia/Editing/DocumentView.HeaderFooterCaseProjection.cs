using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Free.Shared.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;
using ModelAlignment = FreeW.Core.Model.TextAlignment;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record HfCaseSource(Run Run, RunFormatting Formatting, ContentControl? Control);
    private sealed record HfCasePlan(VisualCaseProjection<HfCaseSource> Projection, Paragraph Paragraph, RunFormatting Fallback);
    private readonly List<HfCaseLayout> _headerFooterCaseLayouts = [];
    private readonly Dictionary<Paragraph, string> _headerFooterCaseFallbacks = new(ReferenceEqualityComparer.Instance);
    private readonly record struct HfCaseFieldKey(Run Run, string PageNumber, int PageCount, int Section, int SectionCount, string Culture);
    private readonly Dictionary<HfCaseFieldKey, string?> _headerFooterCaseFieldText = [];
    private static HfCaseFieldKey CaseFieldKey(Run run, HeaderFooterFieldResolutionContext context) =>
        new(run, context.PageNumberText, context.PageCount, context.SectionOrdinal, context.SectionPageCount, (context.Culture ?? CultureInfo.CurrentCulture).Name);
    private string? ResolveCaseFieldText(Run run, HeaderFooterFieldResolutionContext context)
    {
        var key = CaseFieldKey(run, context);
        if (!_headerFooterCaseFieldText.TryGetValue(key, out var text))
        {
            text = HeaderFooterVisualPlanner.ResolveFieldText(run, context);
            _headerFooterCaseFieldText.Add(key, text);
        }
        return text;
    }
    private bool TryGetHeaderFooterCaseFieldText(Run run, HeaderFooterFieldResolutionContext context, out string? text) =>
        _headerFooterCaseFieldText.TryGetValue(CaseFieldKey(run, context), out text);

    // A display projection never replaces semantic run/keyboard/native text. Only this layout owns visual
    // strings and synthetic point sizes, with source-size font metrics retained independently.
    private sealed class HfCaseLayout : IDisposable
    {
        private readonly TextRunCache _shapeCache = new();
        public HfCasePlan Plan { get; }
        public TextLayout Layout { get; }
        public int VisualStart { get; }
        public int VisualLength { get; }
        public int SourceStart { get; }
        public int SourceEnd { get; }
        public double[] Tops { get; }
        public double[] Advances { get; }
        public double[] Baselines { get; }
        public double[] NaturalHeights { get; }
        private double[]? _authoredLeadingOffsets;
        public double Width => Layout.WidthIncludingTrailingWhitespace;
        public bool HasControls => Plan.Projection.Spans.Any(span => span.VisualStart < VisualStart + VisualLength
            && span.VisualStart + span.VisualLength > VisualStart && Plan.Projection.Tokens[span.SourceTokenIndex].SourceToken.Control is not null);
        public ContentControl? ControlAt(Point point)
        {
            foreach (var span in Plan.Projection.Spans)
            {
                var control = Plan.Projection.Tokens[span.SourceTokenIndex].SourceToken.Control;
                if (control is null) continue;
                foreach (var bounds in VisualBounds(span.VisualStart, span.VisualStart + span.VisualLength))
                    if (bounds.Contains(point)) return control;
            }
            return null;
        }
        public double Height => Tops.Length == 0 ? 0 : Tops[^1] + Advances[^1];

        public HfCaseLayout(DocumentView owner, HfCasePlan plan, int start, int length,
            double width, bool wrap, ModelAlignment alignment, ParagraphFormatting? leading, bool legacyBand)
        {
            try
            {
                Plan = plan; VisualStart = start; VisualLength = length;
                var projection = plan.Projection;
                var physical = projection.Spans.Where(s => s.VisualStart < start + length && s.VisualStart + s.VisualLength > start).ToArray();
                var tokens = physical.Select(s => projection.Tokens[s.SourceTokenIndex]).ToArray();
                SourceStart = tokens.Length == 0 ? 0 : tokens.Min(t => t.SourceMap.SourceStart);
                SourceEnd = tokens.Length == 0 ? SourceStart : tokens.Max(t => t.SourceMap.SourceStart + t.SourceMap.SourceLength);
                var properties = new List<(int Start, int End, TextRunProperties Properties)>();
                foreach (var span in physical)
                {
                    var token = projection.Tokens[span.SourceTokenIndex];
                    var from = Math.Max(start, span.VisualStart); var end = Math.Min(start + length, span.VisualStart + span.VisualLength);
                    properties.Add((from - start, end - start, owner.HeaderFooterRunProperties(token.SourceToken.Formatting with { FontSizePt = span.VisualFontSizePoints })));
                }
                var defaults = owner.HeaderFooterRunProperties(plan.Fallback);
                Layout = new TextLayout(new HeaderFooterTextSource(projection.VisualText.Substring(start, length), properties),
                    new GenericTextParagraphProperties(defaults, textAlignment: alignment switch
                    { ModelAlignment.Center => global::Avalonia.Media.TextAlignment.Center, ModelAlignment.Right => global::Avalonia.Media.TextAlignment.Right, _ => global::Avalonia.Media.TextAlignment.Left },
                    textWrapping: wrap ? TextWrapping.Wrap : TextWrapping.NoWrap), maxWidth: wrap || alignment != ModelAlignment.Left ? Math.Max(1, width) : double.PositiveInfinity,
                    textRunCache: _shapeCache);
                Tops = new double[Layout.TextLines.Count]; Advances = new double[Tops.Length]; Baselines = new double[Tops.Length]; NaturalHeights = new double[Tops.Length];
                var top = 0d;
                for (var i = 0; i < Layout.TextLines.Count; i++)
                {
                    var line = Layout.TextLines[i]; var from = start + line.FirstTextSourceIndex; var end = Math.Min(start + length, from + line.Length);
                    var full = physical.Where(s => s.VisualStart < end && s.VisualStart + s.VisualLength > from)
                        .Select(s => projection.Tokens[s.SourceTokenIndex].SourceToken.Formatting).DefaultIfEmpty(plan.Fallback).ToList();
                    if (plan.Paragraph.MarkFormatting is { } mark)
                        full.Add(owner.ResolveRunFmt(mark, plan.Paragraph, null));
                    var baseline = line.Baseline; var descent = line.Height - line.Baseline;
                    foreach (var format in full)
                    {
                        var strut = owner.Build("Ag", format);
                        baseline = Math.Max(baseline, strut.Baseline); descent = Math.Max(descent, strut.Height - strut.Baseline);
                    }
                    var height = baseline + descent;
                    Tops[i] = top; NaturalHeights[i] = height; Baselines[i] = baseline;
                    Advances[i] = leading is not null ? ApplyLineSpacing(height, leading)
                        : legacyBand ? Math.Max(DefaultFontSizePt * PxPerPoint * 1.3, height * 1.15) : height;
                    top += Advances[i];
                }
            }
            catch
            {
                try { Layout?.Dispose(); }
                finally { _shapeCache.Dispose(); }
                throw;
            }
        }
        public bool CanPositionAuthoredLeading(ParagraphFormatting formatting) =>
            formatting.LineRule != LineSpacingRule.Exact
            || NaturalHeights.All(height => ApplyLineSpacing(height, formatting) >= height);

        // Called only for the new whole-paragraph authored-leading route, BEFORE any render item
        // is published. Existing table/default case layouts retain their constructed positions.
        public void PositionAuthoredLeading(ParagraphFormatting formatting)
        {
            if (!CanPositionAuthoredLeading(formatting))
                throw new ArgumentException("A clipped Exact band cannot use authored glyph positioning.", nameof(formatting));
            _authoredLeadingOffsets ??= new double[Tops.Length];
            var top = 0d;
            for (var index = 0; index < Tops.Length; index++)
            {
                var advance = ApplyLineSpacing(NaturalHeights[index], formatting);
                var offset = HeaderFooterAuthoredGlyphOffset(NaturalHeights[index], advance, formatting);
                Tops[index] = top; Advances[index] = advance;
                Baselines[index] += offset - _authoredLeadingOffsets[index];
                _authoredLeadingOffsets[index] = offset;
                top += advance;
            }
        }

        public void Draw(DocumentView owner, DrawingContext context, Point origin)
        {
            foreach (var span in Plan.Projection.Spans)
            {
                var token = Plan.Projection.Tokens[span.SourceTokenIndex];
                if (token.SourceToken.Control is null) continue;
                var start = Math.Max(VisualStart, span.VisualStart); var end = Math.Min(VisualStart + VisualLength, span.VisualStart + span.VisualLength);
                foreach (var bounds in VisualBounds(start, end)) context.FillRectangle(ContentControlShadeBrush, bounds.Translate(new Vector(origin.X, origin.Y)));
            }
            for (var i = 0; i < Layout.TextLines.Count; i++)
                Layout.TextLines[i].Draw(context, new Point(origin.X, origin.Y + Tops[i] + Baselines[i] - Layout.TextLines[i].Baseline));
        }
        public Rect InsertionBounds(int sourceOffset)
        {
            var visual = Math.Clamp(SourceToVisual(sourceOffset, MappingAffinity.Forward), VisualStart, VisualStart + VisualLength) - VisualStart;
            for (var i = 0; i < Layout.TextLines.Count; i++)
            {
                var line = Layout.TextLines[i]; var end = Math.Min(VisualLength, line.FirstTextSourceIndex + line.Length);
                if (visual >= end && i + 1 < Layout.TextLines.Count) continue;
                return new Rect(line.GetDistanceFromCharacterHit(new CharacterHit(visual)), Tops[i], 0, Advances[i]);
            }
            return new Rect(0, 0, 0, Height);
        }
        public int HitTest(Point point)
        {
            for (var i = 0; i < Layout.TextLines.Count; i++)
            {
                if (point.Y >= Tops[i] + Advances[i] && i + 1 < Layout.TextLines.Count) continue;
                var hit = Layout.TextLines[i].GetCharacterHitFromDistance(point.X);
                var offset = Math.Clamp(VisualStart + hit.FirstCharacterIndex + hit.TrailingLength, VisualStart, VisualStart + VisualLength);
                return Plan.Projection.MapVisualToSource(offset, hit.TrailingLength > 0 ? MappingAffinity.Forward : MappingAffinity.Backward)?.SourceOffset ?? SourceStart;
            }
            return SourceStart;
        }
        public IEnumerable<Rect> SelectionBounds(int sourceStart, int sourceEnd) => VisualBounds(
            SourceToVisual(sourceStart, MappingAffinity.Backward), SourceToVisual(sourceEnd, MappingAffinity.Forward));
        private IEnumerable<Rect> VisualBounds(int start, int end)
        {
            start = Math.Max(VisualStart, start); end = Math.Min(VisualStart + VisualLength, end);
            for (var i = 0; i < Layout.TextLines.Count; i++)
            {
                var line = Layout.TextLines[i]; var from = Math.Max(start - VisualStart, line.FirstTextSourceIndex);
                var to = Math.Min(end - VisualStart, Math.Min(VisualLength, line.FirstTextSourceIndex + line.Length));
                if (to <= from) continue;
                foreach (var bounds in line.GetTextBounds(from, to - from))
                    yield return new Rect(bounds.Rectangle.X, Tops[i], bounds.Rectangle.Width, Advances[i]);
            }
        }
        private int SourceToVisual(int offset, MappingAffinity affinity)
        {
            foreach (var token in Plan.Projection.Tokens)
            {
                var map = token.SourceMap; var end = map.SourceStart + map.SourceLength;
                if (offset > end) continue;
                var local = 0;
                if (offset >= end) local = token.SemanticLength;
                else if (offset > map.SourceStart)
                {
                    if (map.IsAtomic) local = affinity == MappingAffinity.Backward ? 0 : token.SemanticLength;
                    else
                    {
                        var boundaries = map.SemanticToSourceBoundaries!;
                        while (local + 1 < boundaries.Count && boundaries[local] < offset) local++;
                        if (boundaries[local] > offset && affinity == MappingAffinity.Backward) local--;
                    }
                }
                return Plan.Projection.MapSemanticToVisual(token.SemanticStart + Math.Max(0, local), affinity);
            }
            return Plan.Projection.VisualText.Length;
        }
        public IEnumerable<(string Text, RunFormatting Format, double X, double Baseline)> PdfSpans()
        {
            for (var i = 0; i < Layout.TextLines.Count; i++)
            {
                var line = Layout.TextLines[i]; var lineStart = VisualStart + line.FirstTextSourceIndex;
                var lineEnd = Math.Min(VisualStart + VisualLength, lineStart + line.Length);
                foreach (var span in Plan.Projection.Spans)
                {
                    var start = Math.Max(lineStart, span.VisualStart); var end = Math.Min(lineEnd, span.VisualStart + span.VisualLength);
                    while (end > start && IsBodySoftLineBreak(Plan.Projection.VisualText[end - 1])) end--;
                    if (end <= start) continue;
                    var token = Plan.Projection.Tokens[span.SourceTokenIndex];
                    yield return (Plan.Projection.VisualText[start..end], token.SourceToken.Formatting with { FontSizePt = span.VisualFontSizePoints },
                        line.GetDistanceFromCharacterHit(new CharacterHit(start - VisualStart)), Tops[i] + Baselines[i]);
                }
            }
        }
        public void Dispose()
        {
            try { Layout.Dispose(); }
            finally { _shapeCache.Dispose(); }
        }
    }

    private HfCasePlan? BuildHeaderFooterCasePlan(Paragraph paragraph, bool tableBold,
        HeaderFooterFieldResolutionContext fieldContext, bool allowOrdinaryFields = false)
    {
        var formats = paragraph.Runs.Select(r => ResolveHeaderFooterTableRunFmt(r, paragraph, tableBold)).ToArray();
        var hasVisualCase = formats.Any(f => f.AllCaps || f.SmallCaps);
        // Table fields use an identity display projection through the same wrapping/source-map
        // adapter. Evaluated text never replaces the authored cache, including an empty cache.
        var ordinaryFields = allowOrdinaryFields && !hasVisualCase
            && paragraph.Runs.Any(run => run.FieldKind != RunFieldKind.None || run.ComplexField is not null);
        if ((!hasVisualCase && !ordinaryFields) || !HeaderFooterTextServicesAvailable()) return null;
        HfCasePlan? Reject(string reason) { _headerFooterCaseFallbacks[paragraph] = reason; return null; }
        var pf = ResolveParagraphFmt(paragraph);
        if (pf.Rtl || pf.Alignment == ModelAlignment.Justify || paragraph.Frame is not null || paragraph.DropCap is not null) return Reject("unsupported-paragraph-context");
        if (paragraph.MarkFormatting is { } mark)
        {
            var resolvedMark = ResolveRunFmt(mark, paragraph, null);
            if (resolvedMark.Rtl || resolvedMark.VerticalAlign != VerticalAlign.Baseline || resolvedMark.PositionPt != 0)
                return Reject("unsupported-paragraph-mark-typography");
        }
        var semantic = new System.Text.StringBuilder(); var tokens = new List<VisualCaseToken<HfCaseSource>>(); var sourceOffset = 0;
        for (var i = 0; i < paragraph.Runs.Count; i++)
        {
            var run = paragraph.Runs[i]; var format = formats[i]; var source = new HfCaseSource(run, format, run.Control);
            if ((!IsUnicodeLiteralRun(run) && run.Control is null && run.FieldKind == RunFieldKind.None && run.ComplexField is null)
                || run.Image is not null || run.EmbeddedObject is not null || run.Equation is not null || run.PreservedDrawing is not null || run.SubDocument is not null
                || run.IsPageBreak || run.IsColumnBreak || run.IsCommentReference || run.Revision != RevisionKind.None || run.FormatRevision is not null
                || run.NestedRevision is not null || run.MoveRevisionId is not null
                || run.TableFormula is not null || run.CrossReference is not null || run.Citation is not null || run.Ruby is not null)
                return Reject("unsupported-run-context");
            if (IsTextHiddenInCurrentView(format) || format.Rtl || format.VerticalAlign != VerticalAlign.Baseline || format.PositionPt != 0
                || format.CharacterSpacingPt != 0 || format.CharacterScalePercent is not (0 or 100) || format.SymbolFont is not null || format.TextEffects is not null
                || format.CharacterBorder is not null || format.Underline || format.Strikethrough || format.DoubleStrikethrough
                || format.Ligatures != LigatureMode.None || format.KerningMinSizePt is not null || RunOpenTypeFeaturePlanner.Build(format).HasFeatures)
                return Reject("unsupported-typography");
            if (format.SmallCaps && (format.Bold || format.Italic || !IsCaseSmallCapsFamily(format.FontFamily))) return Reject("unsupported-smallcaps-face-or-family");
            var fieldText = ResolveCaseFieldText(run, fieldContext); var text = fieldText ?? run.Text;
            if (text.Any(c => c > 127 && !IsBodySoftLineBreak(c))) return Reject("unsupported-unicode");
            if (run.Control?.Kind == ContentControlKind.CheckBox) return Reject("structural-checkbox");
            // The ordinary field adapter can map both visual ends to the same existing anchor
            // when the cache is empty. It invents no source endpoint. Keep the case-only fallback.
            if (!ordinaryFields && fieldText is { Length: > 0 } && run.Text.Length == 0)
                return Reject("zero-length-atomic-source");
            if (fieldText is not null && text.Any(c => c == '\t' || IsBodySoftLineBreak(c))) return Reject("structural-atomic-field");
            if (text.Length > 0)
            {
                if (fieldText is not null)
                    Add(text, VisualCaseSourceMap.Atomic(sourceOffset, run.Text.Length), format);
                else
                {
                    var start = 0;
                    while (start < text.Length)
                    {
                        var control = text[start] == '\t' || IsBodySoftLineBreak(text[start]); var end = start + 1;
                        while (end < text.Length && (text[end] == '\t' || IsBodySoftLineBreak(text[end])) == control) end++;
                        Add(text[start..end], VisualCaseSourceMap.Identity(sourceOffset + start, end - start),
                            control ? format with { AllCaps = false, SmallCaps = false } : format);
                        start = end;
                    }
                }
            }
            sourceOffset += run.Text.Length;
            void Add(string part, VisualCaseSourceMap map, RunFormatting policy)
            {
                tokens.Add(new(source, semantic.Length, part.Length, map, new(policy.FontSizePt ?? DefaultFontSizePt,
                    policy.AllCaps, policy.SmallCaps, policy.LanguageTag, pf.Rtl, policy.Rtl)));
                semantic.Append(part);
            }
        }
        if (semantic.Length == 0) return Reject("empty-source-compatibility");
        var result = VisualCaseProjectionPlanner.Build(semantic.ToString(), tokens);
        if (!result.IsFullySupported) return Reject(string.Join(",", result.Issues.Select(i => i.Reason).Distinct()));
        return new(result, paragraph, formats.FirstOrDefault() ?? ResolveRunFmt(RunFormatting.Default, paragraph, null));
    }
    private static bool IsCaseSmallCapsFamily(string? family) => family is not null && (family.Equals("Calibri", StringComparison.OrdinalIgnoreCase)
        || family.Equals("Carlito", StringComparison.OrdinalIgnoreCase) || family.Equals("Arial", StringComparison.OrdinalIgnoreCase));
    private HeaderFooterFieldResolutionContext CaseFieldContext(string number, int count, int section, int sectionCount) =>
        new(_doc, number, count, section, sectionCount, DateTime.Now, Culture: CultureInfo.CurrentCulture);
    private HfCaseLayout CaseLayout(HfCasePlan plan, int start, int length, double width, bool wrap, ModelAlignment alignment, ParagraphFormatting? leading, bool legacyBand = false)
    { var layout = new HfCaseLayout(this, plan, start, length, width, wrap, alignment, leading, legacyBand); _headerFooterCaseLayouts.Add(layout); return layout; }
    private Point HeaderFooterCaseOrigin(HfRenderItem item) => new(item.X + AlignmentOffset(item.Alignment, item.AvailableWidth, item.CaseLayout!.Width, isLast: true), item.Y);

    private bool EmitHeaderFooterCaseParagraph(Paragraph paragraph, double y, double width, HfTarget? target, HeaderFooterSlotKind slot,
        string pageNumber, int pageCount, int section, int sectionCount, bool tableBold, out double reservation)
    {
        reservation = 0;
        var plan = BuildHeaderFooterCasePlan(paragraph, tableBold, CaseFieldContext(pageNumber, pageCount, section, sectionCount));
        if (plan is null) return false;
        var pf = ResolveParagraphFmt(paragraph); var legacyBand = !HeaderFooterUsesSharedLiteralLayout(paragraph);
        var authoredLeading = HeaderFooterHasAuthoredLeading(pf) ? pf : null;
        var text = plan.Projection.VisualText; var parts = new List<(HfCaseLayout Layout, int Stop)>(); var from = 0; var stop = 0;
        for (var i = 0; i <= text.Length; i++)
            if (i == text.Length || text[i] == '\t')
            {
                if (i > from) parts.Add((CaseLayout(plan, from, i - from, width, false, ModelAlignment.Left, null, legacyBand), stop));
                from = i + 1; stop++;
            }
        if (parts.Count == 0) return false;
        // Preflight ALL tab pieces before changing any line positions. A too-small Exact box
        // falls back to the old natural band for the complete paragraph, preserving visual case.
        if (authoredLeading is not null && parts.Any(part => !part.Layout.CanPositionAuthoredLeading(authoredLeading)))
            authoredLeading = null;
        if (authoredLeading is not null)
            foreach (var part in parts) part.Layout.PositionAuthoredLeading(authoredLeading);
        var firstHeight = parts.Max(p => p.Layout.NaturalHeights.FirstOrDefault());
        reservation = authoredLeading is not null || legacyBand ? parts.Max(p => p.Layout.Height)
            : Math.Max(DefaultFontSizePt * PxPerPoint * 1.3, firstHeight * 1.15)
            + parts.Max(p => Math.Max(0, p.Layout.Height - p.Layout.NaturalHeights.FirstOrDefault()));
        foreach (var part in parts)
        {
            var x = _contentLeft; var available = width; var alignment = pf.Alignment;
            if (stop > 1)
            {
                var stops = pf.TabStops.Where(s => !s.IsClear).OrderBy(s => s.PositionPt).ToArray();
                var tab = part.Stop > 0 && part.Stop <= stops.Length ? stops[part.Stop - 1] : null;
                var position = part.Stop == 0 ? 0 : tab is not null ? tab.PositionPt * PxPerPoint : part.Stop == 1 ? width / 2 : width;
                var tabAlignment = part.Stop == 0 ? TabStopAlignment.Left : tab?.Alignment ?? (part.Stop == 1 ? TabStopAlignment.Center : TabStopAlignment.Right);
                x += position - (tabAlignment == TabStopAlignment.Center ? part.Layout.Width / 2
                    : tabAlignment is TabStopAlignment.Right or TabStopAlignment.Decimal ? part.Layout.Width : 0);
                x = Math.Max(_contentLeft, Math.Min(_contentLeft + width - part.Layout.Width, x));
                alignment = ModelAlignment.Left; available = 0;
            }
            var item = new HfRenderItem { Text = plan.Projection.SemanticText.Substring(part.Layout.VisualStart, part.Layout.VisualLength), Fmt = plan.Fallback,
                X = x, Y = y, AvailableWidth = available, Alignment = alignment, Target = target, OwnerTarget = target, Slot = slot,
                Width = part.Layout.Width, Height = reservation, LineHeight = reservation, ModelStartOffset = part.Layout.SourceStart, CaseLayout = part.Layout };
            _headerFooterItems.Add(item);
        }
        return true;
    }
}
