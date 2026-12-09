using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Invocation-local UI state never enters the model command or accepted history.
    internal sealed class QuickPartSingleLineInvocation
    {
        internal readonly DocumentView Owner;
        internal readonly object State;
        internal QuickPartSingleLineInvocation(DocumentView owner, object state) { Owner = owner; State = state; }
    }

    private sealed record QuickPartStoryState(object Stamp, object Binding, DocumentCommandBus Bus,
        DocumentEditingSession Session, TextDocument Projection, TextDocument Canonical,
        RunFormatting? Pending, object? PendingOwned, object? PendingNamed, bool Tracking,
        ProtectionSettings Protection, bool Final, RunFormatting DefaultRun, ParagraphFormatting DefaultParagraph,
        NamedStyleInputCatalogSnapshot Catalog, object Target, StructuralRevisionSourceWitness[] Sources);
    private sealed record QuickPartNoteTarget(NoteStoryOwner Owner, NoteParagraphAddress? Address, Block[] Roots);
    private sealed record QuickPartHeaderTarget(HfTarget[] Targets, object? SourceStore, object? Store, Paragraph[] Sources);
    private sealed record QuickPartHeaderShapeTarget(HeaderFooterShapeCaretState Start, HeaderFooterShapeCaretState End);
    private sealed record QuickPartCellTarget(BodyNestedParagraph First, Paragraph[] Sources,
        StoryParagraphRangePoint Start, StoryParagraphRangePoint End, RunFormatting Formatting, bool Nested);
    private sealed record QuickPartShapeTarget(ShapeTextSourceTarget Owner, int First, int Last,
        Paragraph[] AllParagraphs, StoryParagraphRangePoint Start, StoryParagraphRangePoint End, RunFormatting Formatting);

    internal QuickPartSingleLineInvocation? CaptureQuickPartSingleLineInsertion()
    {
        if (IsEditingLocked || _textGestureActive) return null;
        try
        {
            object target; Paragraph[] sources;
            if (HasHeaderFooterShapeCaretDomain)
            {
                EnsureHeaderFooterShapeLayout();
                if (!HeaderFooterShapeRange(out var start, out var end)) return null;
                target = new QuickPartHeaderShapeTarget(start, end);
                sources = start.Target.Shape.TextParagraphs.ToArray();
            }
            else if (HasLiveNoteBinding)
            {
                var owner = CurrentNoteInputOwner(); if (owner is null) return null;
                var roots = owner.Roots.ToArray();
                NoteParagraphAddress? address = null;
                if (roots.Length != 0 && !TryLiveNoteTarget(out _, out address, out _, out _, out _, allowTrackedLiteral: true)) return null;
                target = new QuickPartNoteTarget(owner, address, roots);
                sources = address is null ? [] : [address.Paragraph];
            }
            else if (_shapeCaret is { } shapeCaret)
            {
                if (!TryGetShapeTextTarget(shapeCaret.BlockIndex, shapeCaret.RunIndex, _activeShapeTextChildPath, out _, out var shape)
                    || _doc.Blocks.ElementAtOrDefault(shapeCaret.BlockIndex) is not Paragraph anchor) return null;
                var range = CurrentShapeTextSelection ?? (Start: shapeCaret, End: shapeCaret);
                if (!IsValidShapeTextSelection(shape, range, shapeCaret.BlockIndex, shapeCaret.RunIndex)) return null;
                var owner = ShapeTextSourceTarget.ForBody(_doc, shapeCaret.BlockIndex, anchor,
                    shapeCaret.RunIndex, _activeShapeTextChildPath?.ToArray());
                var first = range.Start.TextParagraphIndex; var last = range.End.TextParagraphIndex;
                if (!QuickPartShapePoint(shape.TextParagraphs[first], range.Start.TextRunIndex, range.Start.Offset, out var from)
                    || !QuickPartShapePoint(shape.TextParagraphs[last], range.End.TextRunIndex, range.End.Offset, out var to)) return null;
                var offset = ShapeTextOffset(shape, range.Start);
                var format = PendingFontFormattingForCurrentCaret(shape.TextParagraphs[first], offset)
                    ?? StoryParagraphRunEditPlanner.TypingRun(shape.TextParagraphs[first], offset, string.Empty).Formatting;
                sources = shape.TextParagraphs.ToArray();
                target = new QuickPartShapeTarget(owner, first, last, sources, from, to, format);
            }
            else if (_hfCaret is { } hf)
            {
                var range = NormalizedHfSelection(); var first = range?.Start.ParagraphIndex ?? hf.Target.ParaIdx;
                var last = range?.End.ParagraphIndex ?? hf.Target.ParaIdx;
                var targets = Enumerable.Range(first, last - first + 1).Select(index => HfTargetAt(hf.Target, index)).ToArray();
                sources = targets.Select(GetHfParagraph).OfType<Paragraph>().ToArray();
                if (sources.Length != targets.Length) return null;
                target = new QuickPartHeaderTarget(targets, ResolveHfSourceStore(hf.Target), ResolveHfStore(hf.Target), sources);
            }
            else if (_bodyNestedCaret is not null || _cellCaret is not null)
            {
                if (!CaptureQuickPartCell(out var cell)) return null;
                target = cell; sources = cell.Sources;
            }
            else return null; // BODY belongs to the separately prepared BODY insertion API.
            var canonical = CommandSourceDocument;
            var state = new QuickPartStoryState(CaptureClipboardSelectionStamp(), _caretBindingIdentity, _bus,
                _editingSession, _doc, canonical, _pendingRunFmt, _pendingFontFormatting, _pendingNamedStyle,
                TrackChangesEnabled, canonical.Protection, IsMarkedAsFinal, canonical.DefaultRun,
                canonical.DefaultParagraph with { TabStops = canonical.DefaultParagraph.TabStops.ToArray() },
                new(canonical), target, sources.Select(source => new StructuralRevisionSourceWitness(source)).ToArray());
            return QuickPartStoryCurrent(state) ? new(this, state) : null;
        }
        catch (InvalidOperationException) { return null; }
    }

    internal bool TryInsertQuickPartSingleLine(QuickPartSingleLineInvocation invocation, string text)
    {
        ArgumentNullException.ThrowIfNull(invocation); ArgumentNullException.ThrowIfNull(text);
        if (!ReferenceEquals(invocation.Owner, this) || invocation.State is not QuickPartStoryState state
            || text.Length == 0 || text.IndexOfAny(['\r', '\n']) >= 0 || !QuickPartStoryCurrent(state)) return false;
        return RunTextGesture("Insert Quick Part", () =>
        {
            if (!QuickPartStoryCurrent(state)) return false;
            switch (state.Target)
            {
                case QuickPartNoteTarget:
                    return TryLiveNoteLiteral(text, out var noteApplied, () => QuickPartStoryCurrent(state)) && noteApplied;
                case QuickPartHeaderShapeTarget headerShape:
                    return EditHeaderFooterShapeText(headerShape.Start, headerShape.End, text,
                        invocationCurrent: () => QuickPartStoryCurrent(state));
                case QuickPartHeaderTarget:
                    return HfInsertText(text);
                case QuickPartCellTarget cell:
                    return ApplyQuickPartCell(state, cell, text);
                case QuickPartShapeTarget bodyShape:
                    return ApplyQuickPartShape(state, bodyShape, text);
                default: return false;
            }
        });
    }

    private bool QuickPartStoryCurrent(QuickPartStoryState state)
    {
        if (!ReferenceEquals(state.Binding, _caretBindingIdentity) || !ReferenceEquals(state.Bus, _bus)
            || !ReferenceEquals(state.Session, _editingSession) || !ReferenceEquals(state.Projection, _doc)
            || !ReferenceEquals(state.Canonical, CommandSourceDocument) || IsEditingLocked
            || !MatchesClipboardSelectionStamp(state.Stamp) || !ReferenceEquals(state.Pending, _pendingRunFmt)
            || !ReferenceEquals(state.PendingOwned, _pendingFontFormatting) || !ReferenceEquals(state.PendingNamed, _pendingNamedStyle)
            || state.Tracking != TrackChangesEnabled || state.Protection != state.Canonical.Protection || state.Final != IsMarkedAsFinal
            || state.DefaultRun != state.Canonical.DefaultRun
            || (state.DefaultParagraph with { TabStops = state.Canonical.DefaultParagraph.TabStops }) != state.Canonical.DefaultParagraph
            || !state.DefaultParagraph.TabStops.SequenceEqual(state.Canonical.DefaultParagraph.TabStops)
            || state.DefaultParagraph.InheritedLineSpacing.ExportState() != state.Canonical.DefaultParagraph.InheritedLineSpacing.ExportState()
            || state.DefaultParagraph.InheritedParagraphSpacing.ExportState() != state.Canonical.DefaultParagraph.InheritedParagraphSpacing.ExportState()
            || !state.Catalog.IsCurrent || state.Sources.Any(source => !source.IsCurrent)) return false;
        try
        {
            return state.Target switch
            {
                QuickPartNoteTarget note => HasLiveNoteBinding && note.Owner.Roots.SequenceEqual(note.Roots, ReferenceEqualityComparer.Instance)
                    && (note.Address?.IsCurrent ?? note.Roots.Length == 0),
                QuickPartHeaderShapeTarget shape => HeaderFooterShapeCaretCurrent(shape.Start) && HeaderFooterShapeCaretCurrent(shape.End),
                QuickPartHeaderTarget hf => _hfCaret is not null
                    && ReferenceEquals(hf.SourceStore, ResolveHfSourceStore(hf.Targets[0]))
                    && ReferenceEquals(hf.Store, ResolveHfStore(hf.Targets[0]))
                    && hf.Targets.Where((target, index) => !ReferenceEquals(GetHfParagraph(target), hf.Sources[index])).Any() == false,
                QuickPartCellTarget cell => BodyNestedCurrent(cell.First)
                    && cell.First.Cell.Paragraphs.Skip(cell.First.ParagraphIndex).Take(cell.Sources.Length)
                        .SequenceEqual(cell.Sources, ReferenceEqualityComparer.Instance),
                QuickPartShapeTarget shape => shape.Owner.IsCurrent
                    && shape.Owner.Shape.TextParagraphs.SequenceEqual(shape.AllParagraphs, ReferenceEqualityComparer.Instance),
                _ => false,
            };
        }
        catch (InvalidOperationException) { return false; }
    }

    private bool CaptureQuickPartCell(out QuickPartCellTarget target)
    {
        target = null!; BodyNestedParagraph first, last; Paragraph[] sources; int start, end;
        if (_bodyNestedCaret is { } nested)
        {
            if (TryGetBodySelection(out var selection))
            { first = selection.Paragraphs[0].Target; last = selection.Paragraphs[^1].Target;
                sources = selection.Paragraphs.Select(p => p.Target.Source).ToArray(); start = selection.Start; end = selection.End; }
            else
            {
                if (_bodyNestedAnchor is { } anchor && (!ReferenceEquals(anchor.Target.Source, nested.Target.Source)
                    || anchor.Offset != nested.Offset)) return false;
                first = last = nested.Target; sources = [first.Source]; start = end = nested.Offset;
            }
        }
        else if (_cellCaret is { } caret)
        {
            var anchor = _cellAnchor ?? caret;
            if (SelectedCellRange is not null || caret.TableBlock != anchor.TableBlock || caret.Row != anchor.Row || caret.Col != anchor.Col
                || _doc.Blocks.ElementAtOrDefault(caret.TableBlock) is not Table table
                || caret.Row < 0 || caret.Row >= table.Rows.Count
                || TableGridProjection.At(table.Rows[caret.Row], caret.Col) is not { } slot || slot.StartColumn != caret.Col) return false;
            var forward = CompareCellEndpoints(anchor, caret) <= 0; var from = forward ? anchor : caret; var to = forward ? caret : anchor;
            if (from.ParaIdx < 0 || to.ParaIdx < from.ParaIdx || to.ParaIdx >= slot.Cell.Paragraphs.Count) return false;
            first = CaptureBodyNestedParagraph(caret.TableBlock, table, slot.Cell, caret.Row, caret.Col, from.ParaIdx, []);
            last = CaptureBodyNestedParagraph(caret.TableBlock, table, slot.Cell, caret.Row, caret.Col, to.ParaIdx, []);
            sources = slot.Cell.Paragraphs.Skip(from.ParaIdx).Take(to.ParaIdx - from.ParaIdx + 1).ToArray(); start = from.Offset; end = to.Offset;
        }
        else return false;
        if (!BodyNestedCurrent(first) || !BodyNestedCurrent(last)
            || !TryBodyRunPoint(BodyNestedKeyboardParagraph(first), start, out var fromPoint)
            || !TryBodyRunPoint(BodyNestedKeyboardParagraph(last), end, out var toPoint)) return false;
        var raw = BodyRunPointOffset(first.Source, fromPoint);
        target = new(first, sources, new(fromPoint.Source, fromPoint.Index, fromPoint.Offset, fromPoint.AfterAtomic),
            new(toPoint.Source, toPoint.Index, toPoint.Offset, toPoint.AfterAtomic),
            PendingFontFormattingForCurrentCaret(first.Source, raw) ?? ActiveFormatting(first.Source, raw), _bodyNestedCaret is not null);
        return true;
    }

    private StoryParagraphRangeEditPlan? QuickPartRangePlan(QuickPartStoryState state, IReadOnlyList<Paragraph> sources,
        StoryParagraphRangePoint from, StoryParagraphRangePoint to, RunFormatting format, string text)
    {
        // Clock/author are observed only after the captured authority has passed. Recheck afterwards.
        var author = state.Tracking ? RevisionAuthor : null;
        if (!QuickPartStoryCurrent(state)) return null;
        var date = state.Tracking ? _editingSession.RevisionDateXmlForEdit() : null;
        if (!QuickPartStoryCurrent(state)) return null;
        return StoryParagraphRangeEditPlanner.Plan(sources, from, to, text, format, state.Tracking, author, date);
    }

    private bool ApplyQuickPartCell(QuickPartStoryState state, QuickPartCellTarget cell, string text)
    {
        var plan = QuickPartRangePlan(state, cell.Sources, cell.Start, cell.End, cell.Formatting, text);
        if (plan is null || plan.Outcome != StoryParagraphRangeEditOutcome.Planned || !QuickPartStoryCurrent(state)) return false;
        var first = cell.First;
        var command = SourceBoundCellParagraphSpliceCommand.TryCreate(_doc, first.Block, first.Ancestors,
            first.Row, first.Column, first.ParagraphIndex, cell.Sources, plan.Paragraphs, "Insert Quick Part");
        if (command is null || !QuickPartStoryCurrent(state)) return false;
        _bus.Execute(command);
        var applied = command.IsApplied; // Capture before the outer quiet scope publishes observers.
        if (!applied) return false;
        var accepted = CaptureBodyNestedParagraph(first.Block, first.Table, first.Cell, first.Row, first.Column,
            first.ParagraphIndex + plan.CaretParagraphIndex, first.Ancestors);
        if (cell.Nested) RefreshBodyNestedCaretAtRunBoundary(accepted, plan.Caret);
        else
        {
            var address = new KeyboardParagraph(accepted.Source, first.Block, first.Row, first.Column, accepted.ParagraphIndex);
            if (!TryMapCellFindBoundary(address, plan.CaretTextOffset, sourceToDisplay: true, out var offset))
                throw new InvalidOperationException("The accepted cell insertion has no exact display caret boundary.");
            ClearBodyNestedCaret(); ClearPendingFontFormatting();
            _cellCaret = (first.Block, first.Row, first.Column, accepted.ParagraphIndex, offset); _cellAnchor = _cellCaret;
            _cellBlockAnchor = null; _cellBlockFocus = null;
            InvalidateLayoutAndVisual();
            if (_laidOutWidth < 0) Relayout(_textGestureActive ? _textGestureLayoutWidth : FallbackWidth);
            _caret = new(first.Block, FindCellGlyphOffset(first.Block, first.Row, first.Column, accepted.ParagraphIndex, offset));
            _selectionAnchor = _caret; CaretMoved?.Invoke();
        }
        return applied;
    }

    private bool ApplyQuickPartShape(QuickPartStoryState state, QuickPartShapeTarget shape, string text)
    {
        var sources = shape.AllParagraphs.Skip(shape.First).Take(shape.Last - shape.First + 1).ToArray();
        var plan = QuickPartRangePlan(state, sources, shape.Start, shape.End, shape.Formatting, text);
        if (plan is null || plan.Outcome != StoryParagraphRangeEditOutcome.Planned || !QuickPartStoryCurrent(state)) return false;
        var replacement = shape.AllParagraphs.Take(shape.First).Concat(plan.Paragraphs).Concat(shape.AllParagraphs.Skip(shape.Last + 1)).ToArray();
        var command = new ReplaceSourceBoundShapeTextParagraphsCommand(shape.Owner, replacement, "Insert Quick Part");
        if (!QuickPartStoryCurrent(state)) return false;
        _bus.Execute(command);
        var applied = command.IsApplied;
        if (!applied || _shapeCaret is not { } caret) return applied;
        _shapeCaret = ShapeTextPositionAtOffset(shape.Owner.Shape, caret.BlockIndex, caret.RunIndex,
            shape.First + plan.CaretParagraphIndex, plan.CaretTextOffset);
        _shapeSelectionAnchor = _shapeCaret; ClearPendingFontFormatting(); InvalidateLayoutAndVisual(); CaretMoved?.Invoke();
        return applied;
    }

    private static bool QuickPartShapePoint(Paragraph paragraph, int index, int offset, out StoryParagraphRangePoint point)
    {
        point = default;
        if (paragraph.Runs.Count == 0) return index == 0 && offset == 0;
        if (index < 0 || index >= paragraph.Runs.Count || offset < 0 || offset > paragraph.Runs[index].Text.Length) return false;
        var run = paragraph.Runs[index];
        if (SplitsDisplaySelectionSurrogate(run.Text, offset)) return false;
        point = new(run, index, offset); return true;
    }
}
