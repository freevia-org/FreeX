using Avalonia;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed class EquationPdfSaveContext
    {
        private readonly Func<bool> _current;
        private bool _admitted;
        internal EquationPdfSaveContext(DocumentView owner)
        {
            var document = owner._doc; var commands = owner._bus;
            var generation = owner._clipboardModelGeneration; var bound = owner.HasBoundHistory;
            var review = owner.CurrentReviewDisplayPolicy;
            _current = () => ReferenceEquals(owner._doc, document) && ReferenceEquals(owner._bus, commands)
                && owner._clipboardModelGeneration == generation && owner.HasBoundHistory == bound
                && (!bound || owner.IsBoundHistoryCurrent) && owner.CurrentReviewDisplayPolicy == review;
        }
        internal void AdmitMath() => _admitted = true;
        internal void EnsureCurrent()
        {
            if (_admitted && !_current()) throw EquationPdfSourceChanged();
        }
    }

    // Capture every admitted math owner before any native recorder can reenter the host. A math
    // family name is not ownership: ordinary text may use the same family. These are the complete
    // paragraph's original display offsets, not a second source/caret mapping policy.
    private sealed class EquationPdfSources
    {
        private readonly DocumentView _owner;
        private readonly EquationPdfSaveContext _localContext;
        private readonly EquationPdfSaveContext? _originalContext;
        private readonly DocumentViewSurfacePlan _surface;
        private readonly int _placementCount;
        // One canonical paragraph may occur in multiple physical cells. Its graph can be equal
        // while an admitted occurrence is replaced; retain each complete owner address separately.
        private readonly Dictionary<EquationPdfOccurrence, EquationPdfParagraph> _sources = [];
        private readonly record struct EquationPdfOccurrence(Paragraph Paragraph, int Block,
            int Row, int Column, int ParagraphIndex, BodyNestedParagraph? Body, NativeNoteParagraph? Note);
        private readonly Dictionary<int, PlacedChar> _placements = [];

        internal EquationPdfSources(DocumentView owner, EquationPdfSaveContext? originalContext)
        {
            _owner = owner; _localContext = new(owner); _originalContext = originalContext;
            _surface = owner._surfacePlan; _placementCount = owner._placed.Count;
            for (var index = 0; index < _placementCount; index++)
            {
                var glyph = owner._placed[index];
                if (glyph.Sentinel || glyph.ShapedText is not null || glyph.Ch == '\0'
                    || owner.IsTextHiddenInCurrentView(glyph.Fmt)
                    || !owner.CurrentReviewDisplayPolicy.RevisionDecision(glyph.Revision).IsTextVisible) continue;
                var paragraph = ParagraphFor(owner, glyph);
                if (paragraph is null)
                {
                    if (glyph.EquationElement is not null) throw EquationPdfSourceChanged();
                    continue;
                }
                if (!paragraph.Runs.Any(run => run.Equation is not null)) continue;
                var key = new EquationPdfOccurrence(paragraph, glyph.Block, glyph.CellRow,
                    glyph.CellCol, glyph.CellParaIdx, glyph.BodyTarget, glyph.NoteTarget);
                if (!_sources.TryGetValue(key, out var source))
                {
                    source = new(owner, paragraph, glyph);
                    _sources.Add(key, source);
                }
                var local = glyph.IsCell ? glyph.CellParaOffset : glyph.Offset;
                if (source.Ranges.Any(range => local >= range.Start && local < range.End))
                    _placements.Add(index, glyph);
                else if (glyph.EquationElement is not null) throw EquationPdfSourceChanged();
            }
            if (_placements.Count > 0) { _localContext.AdmitMath(); _originalContext?.AdmitMath(); }
            EnsureContext();
        }

        internal bool Contains(PlacedChar glyph, int index)
        {
            EnsureContext();
            if (!_placements.TryGetValue(index, out var before)) return false;
            if (!before.Equals(glyph)) throw EquationPdfSourceChanged();
            return true;
        }
        private void EnsureContext()
        {
            if (_placements.Count == 0) return;
            _localContext.EnsureCurrent(); _originalContext?.EnsureCurrent();
            if (!ReferenceEquals(_surface, _owner._surfacePlan) || _owner._placed.Count != _placementCount)
                throw EquationPdfSourceChanged();
        }
        internal void EnsureCurrent()
        {
            if (_placements.Count == 0) return;
            EnsureContext();
            foreach (var (index, placement) in _placements)
                if (!_owner._placed[index].Equals(placement)) throw EquationPdfSourceChanged();
            // Validate each owner once after all painting, not once per displayed character.
            foreach (var source in _sources.Values)
                if (!source.IsCurrent(_owner)) throw EquationPdfSourceChanged();
        }
        private static Paragraph? ParagraphFor(DocumentView owner, PlacedChar glyph) =>
            glyph.BodyTarget is { } body ? owner.BodyNestedCurrent(body) ? body.Source : null
            : glyph.NoteTarget is { } note ? owner.NativeNoteTargetIsCurrent(note) ? note.Address.Paragraph : null
            : glyph.IsCell ? owner.GetCellParagraph(glyph.Block, glyph.CellRow, glyph.CellCol, glyph.CellParaIdx)
            : glyph.Block >= 0 && glyph.Block < owner._doc.Blocks.Count ? owner._doc.Blocks[glyph.Block] as Paragraph : null;

        private sealed record SourceRun(Run Source, string Text, RunFormatting Formatting, string? Style,
            RevisionKind Revision, string? Author, string? Date, FormatRevision? FormatRevision,
            string? Url, string? Anchor, string? Tooltip, object?[] MathGraph, RunDisplayProjection Projection);
        private sealed class EquationPdfParagraph
        {
            private readonly Paragraph _paragraph;
            private readonly ParagraphFormatting _formatting, _effective;
            private readonly string? _style;
            private readonly SourceRun[] _runs;
            private readonly Func<bool> _physicalCurrent;
            private readonly PlacedChar _address;
            internal List<(int Start, int End)> Ranges { get; } = [];
            internal EquationPdfParagraph(DocumentView owner, Paragraph paragraph, PlacedChar address)
            {
                _paragraph = paragraph; _address = address; _formatting = paragraph.Formatting;
                _effective = owner.ResolveParagraphFmt(paragraph); _style = paragraph.StyleId;
                var root = owner._doc.Blocks[address.Block];
                var table = address.BodyTarget is null && address.NoteTarget is null ? root as Table : null;
                var row = table is not null && address.IsCell ? table.Rows[address.CellRow] : null;
                var cell = row is null ? null : owner.GetCellModel(address.Block, address.CellRow, address.CellCol);
                _physicalCurrent = () => address.Block >= 0 && address.Block < owner._doc.Blocks.Count
                    && ReferenceEquals(owner._doc.Blocks[address.Block], root)
                    && ReferenceEquals(ParagraphFor(owner, address), paragraph)
                    && (row is null || address.CellRow < table!.Rows.Count
                        && ReferenceEquals(table.Rows[address.CellRow], row)
                        && ReferenceEquals(owner.GetCellModel(address.Block, address.CellRow, address.CellCol), cell));
                var runs = new List<SourceRun>(); var offset = 0;
                for (var index = 0; index < paragraph.Runs.Count; index++)
                {
                    var run = paragraph.Runs[index];
                    var projection = owner.ResolveRunDisplayProjection(paragraph, run, index, address.Block, address.IsCell);
                    var end = checked(offset + projection.DisplayText.Length);
                    if (run.Equation is not null) Ranges.Add((offset, end));
                    runs.Add(new(run, run.Text, run.Formatting, run.StyleId, run.Revision, run.RevisionAuthor,
                        run.RevisionDateXml, run.FormatRevision, run.HyperlinkUrl, run.HyperlinkAnchor,
                        run.HyperlinkTooltip, EquationGraph(run.Equation), projection));
                    offset = end;
                }
                _runs = runs.ToArray();
            }
            internal bool IsCurrent(DocumentView owner)
            {
                if (!_physicalCurrent() || _paragraph.Runs.Count != _runs.Length
                    || _paragraph.Formatting != _formatting || _paragraph.StyleId != _style
                    || owner.ResolveParagraphFmt(_paragraph) != _effective) return false;
                for (var index = 0; index < _runs.Length; index++)
                {
                    var before = _runs[index]; var run = _paragraph.Runs[index];
                    if (!ReferenceEquals(run, before.Source) || run.Text != before.Text
                        || !ReferenceEquals(run.Formatting, before.Formatting) || run.StyleId != before.Style
                        || run.Revision != before.Revision || run.RevisionAuthor != before.Author
                        || run.RevisionDateXml != before.Date || !ReferenceEquals(run.FormatRevision, before.FormatRevision)
                        || run.HyperlinkUrl != before.Url || run.HyperlinkAnchor != before.Anchor
                        || run.HyperlinkTooltip != before.Tooltip || !SameEquationGraph(before.MathGraph, EquationGraph(run.Equation))) return false;
                    var now = owner.ResolveRunDisplayProjection(_paragraph, run, index, _address.Block, _address.IsCell);
                    var old = before.Projection;
                    if (now.DisplayText != old.DisplayText || now.Formatting != old.Formatting
                        || now.IsAtomic != old.IsAtomic || now.IsHidden != old.IsHidden || now.Tokens.Count != old.Tokens.Count) return false;
                    for (var token = 0; token < now.Tokens.Count; token++)
                        if (now.Tokens[token].Text != old.Tokens[token].Text
                            || now.Tokens[token].Formatting != old.Tokens[token].Formatting) return false;
                }
                return true;
            }
        }
    }

    // Only the mutable math graph is witnessed. Immutable MathRun records retain all their scalar
    // and raw-OMML fields by reference; every mutable equation/list/matrix edge and string is copied
    // into the witness in order. No serializer, linearization, writer or model/cache mutation runs.
    private static object?[] EquationGraph(Equation? equation)
    {
        var result = new List<object?>(); var pending = new Stack<object?>(); pending.Push(equation);
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        while (pending.TryPop(out var node))
        {
            result.Add(node);
            if (node is null || node is string || node is ValueType && node is not System.Collections.IEnumerable
                || !seen.Add(node)) continue;
            switch (node)
            {
                case Equation math:
                    pending.Push(math.Justification); pending.Push(math.IsDisplayMath); pending.Push(math.Runs);
                    break;
                case MathRun run:
                    var children = new object?[] { run.ScriptBaseEquation, run.ScriptSubEquation, run.ScriptSupEquation,
                        run.NumeratorEquation, run.DenominatorEquation, run.RadicandEquation, run.DegreeEquation,
                        run.DelimiterContentEquation, run.FunctionArgumentEquation, run.FunctionNameEquation,
                        run.NAryLowerLimitEquation, run.NAryUpperLimitEquation, run.NAryOperandEquation,
                        run.DecoratorBaseEquation, run.AdditionalDelimiterArguments, run.AdditionalDelimiterContentEquations, run.Matrix };
                    for (var index = children.Length - 1; index >= 0; index--) pending.Push(children[index]);
                    break;
                case MathMatrix matrix:
                    pending.Push(matrix.CellEquations); pending.Push(matrix.Rows);
                    break;
                case System.Collections.IEnumerable list:
                    var values = list.Cast<object?>().ToArray();
                    for (var index = values.Length - 1; index >= 0; index--) pending.Push(values[index]);
                    break;
            }
        }
        return result.ToArray();
    }
    private static bool SameEquationGraph(object?[] before, object?[] now) => before.Length == now.Length
        && !before.Where((node, index) => node is null || node is string || node is ValueType
            ? !Equals(node, now[index]) : !ReferenceEquals(node, now[index])).Any();
    private static InvalidOperationException EquationPdfSourceChanged() =>
        new("The equation source or layout changed during PDF export.");

    private IReadOnlyList<PdfDrawOp> RecordEquationPdfGlyph(PlacedChar glyph, int placedIndex,
        int page, double pageHeightPt, ShapedPdfExportSource fonts, ReviewDisplayPolicy reviewPolicy,
        IReadOnlyDictionary<string, string> revisionColors)
    {
        if (IsTextHiddenInCurrentView(glyph.Fmt)) return [];
        var decision = reviewPolicy.RevisionDecision(glyph.Revision);
        var formatting = glyph.IsHyperlink ? glyph.Fmt with
        {
            ColorHex = string.IsNullOrWhiteSpace(glyph.Fmt.ColorHex) ? HyperlinkColorHex : glyph.Fmt.ColorHex,
            Underline = true,
        } : glyph.Fmt;
        var drawY = glyph.Y;
        if (glyph.Fmt.VerticalAlign == VerticalAlign.Superscript)
        {
            formatting = formatting with { FontSizePt = (formatting.FontSizePt ?? DefaultFontSizePt) * SuperSubScale };
            drawY += glyph.LineHeight * SuperYRaiseFraction;
        }
        else if (glyph.Fmt.VerticalAlign == VerticalAlign.Subscript)
        {
            formatting = formatting with { FontSizePt = (formatting.FontSizePt ?? DefaultFontSizePt) * SuperSubScale };
            drawY += glyph.LineHeight * SubYLowerFraction;
        }
        var revisionColor = ReviewRevisionColorPlanner.ResolveColorHex(revisionColors, glyph.RevisionAuthor);
        if (decision.IsRevisionStylingApplied) formatting = formatting with { ColorHex = revisionColor };
        var formatHighlighted = glyph.HasFormatRevision && reviewPolicy.ShouldHighlightFormattingChanges;
        var formatColor = ReviewRevisionColorPlanner.ResolveColorHex(revisionColors, glyph.FormatRevisionAuthor);
        if (formatHighlighted && string.IsNullOrWhiteSpace(formatting.ColorHex))
            formatting = formatting with { ColorHex = formatColor };
        var baselineOffset = RunBaselinePositionPlanner.ResolveOffsetDip(formatting, PxPerPoint);
        var positioned = Math.Abs(baselineOffset) < 0.001 ? glyph : glyph with { Y = glyph.Y + baselineOffset };
        var decoration = RunDecorationVisualPlanner.Build(glyph.Fmt, PxPerPoint);

        // Record the existing painter while its measured fonts/layout are alive. The same native
        // recursive math drawing supplies fractions, radicals, matrices and their vector strokes;
        // neither the U+FFFC layout stop nor a second approximation is a printable equation.
        if (!TryRecordPdfGlyphText(context =>
        {
            if (decoration.HasBackground)
                context.FillRectangle(BrushFor(decoration.BackgroundColorHex),
                    new Rect(glyph.X, glyph.Y, Math.Max(1, glyph.W), glyph.LineHeight));
            if (glyph.EquationElement is { } element)
            {
                DrawEquationVisualElement(context, element,
                    new Rect(glyph.X, glyph.Y, glyph.W, glyph.LineHeight), formatting);
                return;
            }
            context.DrawText(Build(glyph.Ch.ToString(), formatting, glyph.Fmt),
                new Point(glyph.X, drawY + baselineOffset));
            DrawCharacterBorder(context, placedIndex, glyph, decoration);
            if (formatting.Underline)
                DrawDecoration(context, positioned, positioned.Y + glyph.LineHeight * 0.82, formatting);
            DrawStrikethroughDecorations(context, positioned, formatting);
            DrawRevisionDecoration(context, positioned, decision, revisionColor);
            if (formatHighlighted) DrawFormatRevisionDecoration(context, positioned, formatColor);
        }, page, pageHeightPt, fonts, out var operations, allowGeometryOnly: true))
            throw new NotSupportedException("PDF export cannot preserve an equation's physical font or drawing operations.");
        return operations;
    }

    private void AppendEquationPdfLink(List<List<PdfLinkOverlay>> pages, PlacedChar glyph, int page)
    {
        if (glyph.Link is not { HasTarget: true } link) return;
        while (pages.Count <= page) pages.Add([]);
        pages[page].Add(new PdfLinkOverlay(
            Math.Max(0, (glyph.X - _surfacePlan.RenderedPageLeftDip(page)) / PxPerPoint),
            Math.Max(0, (glyph.Y - _surfacePlan.PageTopDip(page)) / PxPerPoint),
            Math.Max(1, glyph.W) / PxPerPoint, Math.Max(1, glyph.LineHeight) / PxPerPoint,
            link.IsExternal ? link.Url : null, link.Tooltip,
            link.IsInternal ? link.Anchor?.TrimStart('#').Trim() : null));
    }
}
