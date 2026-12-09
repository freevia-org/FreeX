using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private NoteStoryOwner? CurrentNoteOwner() => IsLiveNoteBindingCurrent && _liveNoteOwnerDocument is { } document && _liveNoteId is { } id
        ? NoteStoryOwner.Capture(document, id, _liveNoteIsFootnote) : null;

    private bool TryLiveNoteTarget(out NoteStoryOwner owner, out NoteParagraphAddress address, out KeyboardParagraph display,
        out int start, out int end, bool allowTrackedLiteral = false)
    {
        owner = null!; address = null!; display = null!; start = end = 0;
        try
        {
            // Capture validates the canonical graph as well as the selected address. A stale
            // ancestor or control must refuse input before either can become a new authority.
            if (CurrentNoteOwner() is not { } current || TrackChangesEnabled && !allowTrackedLiteral || _shapeCaret is not null || _hfCaret is not null
                || SelectedCellRange is not null || _selectedFloating is not null || _selectedInlineObject is not null) return false;
            if (TryResolveDisplaySelection(out var selection))
            {
                display = selection.Address; start = Math.Min(selection.Anchor, selection.Active); end = Math.Max(selection.Anchor, selection.Active);
            }
            else if (TryResolveCollapsedDisplayCaret(out var caret, out var offset)) { display = caret; start = end = offset; }
            else return false;
            owner = current;
            address = display.NoteTarget?.Address ?? current.ParagraphAddress(display.Model);
            if (!address.IsCurrent) return false;
        }
        catch (InvalidOperationException) { return false; }
        return true;
    }

    private NoteStoryOwner? CurrentNoteInputOwner()
    {
        try { return CurrentNoteOwner(); }
        catch (InvalidOperationException) { return null; }
    }

    private bool TryNotePoint(KeyboardParagraph address, int offset, out NoteTextPoint point)
    {
        point = default;
        var spans = BuildDisplaySelectionSpans(address); var text = string.Concat(spans.Select(span => span.DisplayText));
        if (offset < 0 || offset > text.Length || SplitsDisplaySelectionSurrogate(text, offset)) return false;
        NoteTextPoint? literal = null; NoteTextPoint? atomic = null; var position = 0;
        foreach (var span in spans)
        {
            var end = position + span.DisplayText.Length;
            if (ResolveRunDisplayProjection(address.Model, span.SourceRun, span.SourceRunIndex, address.BlockIndex, address.RowIndex >= 0).IsHidden)
            { position = end; continue; }
            if (span.IsAtomic)
            {
                // A zero-display object has two raw sides at one glyph offset. The current native
                // caret has no source-run affinity for that case; do not borrow a later control.
                if (span.DisplayText.Length == 0 && offset == position) return false;
                if (offset > position && offset < end) return false;
                if (offset == position) atomic ??= new(span.SourceRun, span.SourceRunIndex, 0);
                if (offset == end) atomic = new(span.SourceRun, span.SourceRunIndex, span.SourceRun.Text.Length, true);
            }
            else if (offset >= position && offset <= end
                && TryLiteralDisplayBoundary(span.SourceRun,
                    ResolveRunDisplayProjection(address.Model, span.SourceRun, span.SourceRunIndex, address.BlockIndex, address.RowIndex >= 0),
                    span.DisplayToModelBoundaries?[offset - position] ?? offset - position, out _))
            {
                var local = span.DisplayToModelBoundaries?[offset - position] ?? offset - position;
                var candidate = new NoteTextPoint(span.SourceRun, span.SourceRunIndex, local);
                // An actual empty editable control at this raw boundary owns its insertion prototype.
                if (span.SourceRun.Text.Length == 0 && span.SourceRun.Control is not null) { point = candidate; return true; }
                literal ??= candidate;
            }
            position = end;
        }
        if ((literal ?? atomic) is { } found) { point = found; return true; }
        if (address.Model.Runs.Count == 0 && offset == 0) { point = new(null, 0, 0); return true; }
        return false;
    }

    private bool NoteContentInputAllowed(Paragraph paragraph, NoteTextPoint point) => !IsEditingLocked
        || point.SourceRun is { Control: not null } run && ContentControlInteractionPlanner.CanEditExistingContentControl(run, RestrictEditingPolicy)
        || paragraph.BlockContentControl is { } block && ContentControlInteractionPlanner.CanEditExistingBlockContentControl(block, RestrictEditingPolicy);

    private bool TryLiveNoteLiteral(string text) => TryLiveNoteLiteral(text, out _);

    private bool TryLiveNoteLiteral(string text, out bool applied, Func<bool>? invocationCurrent = null)
    {
        applied = false;
        if (!HasLiveNoteBinding) return false;
        if (!TryLiveNoteTarget(out var owner, out var address, out var display, out var start, out var end, allowTrackedLiteral: true))
        {
            // A truly empty note has a derived caret paragraph until the first authored edit.
            if (text.Length > 0 && text.IndexOfAny(['\r', '\n']) < 0 && !IsEditingLocked && !TrackChangesEnabled && CurrentNoteInputOwner() is { Roots.Count: 0 } empty && !empty.Document.TrackRevisions)
            {
                var paragraph = new Paragraph(); paragraph.Runs.Add(new Run(text, _pendingRunFmt ?? ParagraphMarkFormatting.GetRawSeed(CurrentParagraph() ?? paragraph)));
                if (invocationCurrent is not null && !invocationCurrent()) return true;
                _bus.Execute(new NoteStoryEditCommand(empty.PrepareSplice(empty.RootContainer(), 0, 0, [paragraph])));
                applied = true;
                PlaceNoteCaret(paragraph, text.Length); ClearPendingFontFormatting();
            }
            return true;
        }
        if (!TryNotePoint(display, start, out var from) || !TryNotePoint(display, end, out var to)
            || !NoteContentInputAllowed(display.Model, from)) return true;
        if (!NoteSelectionIsLiteral(display, start, end, from, to)) return true;
        // The display includes the rendered reference marker; pending targets own raw source offsets.
        if (!NoteLiteralEditPlanner.TryOffset(address.Paragraph, from, out var insertionOffset)) return true;
        var formatting = PendingFontFormattingForCurrentCaret(display.Model, insertionOffset);
        if (start == end && NoteLiteralEditPlanner.TryOffset(address.Paragraph, from, out var raw)
            && PreparePendingNamedStyleInput(address.Paragraph, raw, text) is { } styledInput)
        {
            var styledPlan = NoteEditorPlanner.NamedStyleLiteral(address, from, text,
                formatting ?? styledInput.Intent.Formatting, styledInput.Intent.StyleId, out var command);
            applied = ApplyNotePlan(styledPlan, "Edit note text", invocationCurrent);
            if (applied) styledInput.Receipt = command?.Receipt;
            return true;
        }
        NoteEditorPlan? plan;
        if (TrackChangesEnabled)
        {
            var author = RevisionAuthor;
            if (invocationCurrent is not null && !invocationCurrent()) return true;
            var date = _editingSession.RevisionDateXmlForEdit();
            if (invocationCurrent is not null && !invocationCurrent()) return true;
            plan = NoteEditorPlanner.TrackedLiteral(address, from, to, text, author, date, formatting);
        }
        else plan = NoteEditorPlanner.Literal(address, from, to, text, formatting);
        applied = ApplyNotePlan(plan, "Edit note text", invocationCurrent); return true;
    }

    private bool TryLiveNoteDelete(bool backward)
    {
        if (!HasLiveNoteBinding) return false;
        if (!TryLiveNoteTarget(out var owner, out var address, out var display, out var start, out var end, allowTrackedLiteral: true)) return true;
        var advancePastKeptText = !backward && start == end;
        if (start == end)
        {
            var range = TextElementDeletionPlanner.Plan(KeyboardParagraphText(display), start, backward);
            if (range is null)
            {
                if (IsEditingLocked) return true;
                var blocks = owner.ContainerBlocks(address.Container); var index = -1;
                for (var i = 0; i < blocks.Count; i++) if (ReferenceEquals(blocks[i], display.Model)) { index = i; break; }
                var other = backward ? index - 1 : index + 1;
                if (other >= 0 && other < blocks.Count && blocks[other] is Paragraph paragraph)
                    ApplyNotePlan(backward ? NoteEditorPlanner.Join(owner.ParagraphAddress(paragraph), address)
                        : NoteEditorPlanner.Join(address, owner.ParagraphAddress(paragraph)), "Join note paragraphs");
                return true;
            }
            start = range.Value.Start; end = range.Value.End;
        }
        if (TryNotePoint(display, start, out var from) && TryNotePoint(display, end, out var to)
            && NoteContentInputAllowed(display.Model, from) && NoteSelectionIsLiteral(display, start, end, from, to))
            ApplyNotePlan(TrackChangesEnabled
                ? NoteEditorPlanner.TrackedLiteral(address, from, to, "", RevisionAuthor, _editingSession.RevisionDateXmlForEdit(),
                    advancePastKeptText: advancePastKeptText)
                : NoteEditorPlanner.Literal(address, from, to, ""), "Delete note text");
        return true;
    }

    private bool TryLiveNoteEnter()
    {
        if (!HasLiveNoteBinding) return false;
        if (!IsEditingLocked && !TrackChangesEnabled && CurrentNoteInputOwner() is { Roots.Count: 0 } empty && !empty.Document.TrackRevisions)
        {
            MaterializeEmptyNote(empty, ["", ""]); return true;
        }
        if (!TryLiveNoteTarget(out _, out var address, out var display, out var start, out var end) || IsEditingLocked) return true;
        if (start == end && display.Model.PlainText.Length == 0 && display.Model.Formatting.ListKind != ListKind.None
            && display.Model.Runs.All(run => run.NoteReferenceMark == (_liveNoteIsFootnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote)
                || !StoryParagraphRunEditPlanner.IsAtomic(run) && run.Text.Length == 0))
        {
            var format = display.Model.Formatting.ListLevel == 0
                ? display.Model.Formatting with { ListKind = ListKind.None, ListLevel = 0 }
                : display.Model.Formatting with { ListLevel = display.Model.Formatting.ListLevel - 1 };
            var target = display.RowIndex < 0 ? ParagraphFormattingTarget.ForBody(_doc, display.BlockIndex, display.Model)
                : ParagraphFormattingTarget.ForCell(_doc, display.BlockIndex, display.RowIndex, display.GridColumnIndex, display.ParagraphIndex, display.Model);
            if (target.CanFormat) { _bus.Execute(new SourceBoundParagraphFormattingCommand(target, format)); PlaceNoteCaret(display.Model, 0); }
            return true;
        }
        if (!TryNotePoint(display, start, out var point) || !TryNotePoint(display, end, out var to)
            || !NoteSelectionIsLiteral(display, start, end, point, to)) return true;
        var next = display.Model.StyleId is { } id && _doc.Styles.TryGetValue(id, out var style) && style.NextStyleId is { } nextId
            && _doc.Styles.ContainsKey(nextId) ? nextId : null;
        ApplyNotePlan(start == end ? NoteEditorPlanner.Split(address, point, next)
            : NoteEditorPlanner.PasteLines(address, point, to, ["", ""], nextStyle: next), "Split note paragraph"); return true;
    }

    private bool TryLiveNotePaste(string? text, DocumentPasteTextKind kind, out bool pasted)
    {
        pasted = false; if (!HasLiveNoteBinding) return false;
        var payload = _editingSession.Interaction.PlanPasteText(text, kind);
        if (payload.HasText && !IsEditingLocked && !TrackChangesEnabled && CurrentNoteInputOwner() is { Roots.Count: 0 } empty && !empty.Document.TrackRevisions)
        {
            MaterializeEmptyNote(empty, payload.Lines); pasted = true; return true;
        }
        if (!payload.HasText || TrackChangesEnabled && payload.Lines.Count != 1
            || !TryLiveNoteTarget(out _, out var address, out var display, out var start, out var end, allowTrackedLiteral: true)
            || !TryNotePoint(display, start, out var from) || !TryNotePoint(display, end, out var to)
            || !NoteContentInputAllowed(display.Model, from) || !NoteSelectionIsLiteral(display, start, end, from, to)
            || !NoteLiteralEditPlanner.TryOffset(address.Paragraph, from, out var rawStart)) return true;
        var formatting = PendingFontFormattingForCurrentCaret(display.Model, rawStart);
        var plan = TrackChangesEnabled
            ? NoteEditorPlanner.TrackedLiteral(address, from, to, payload.Lines[0], RevisionAuthor, _editingSession.RevisionDateXmlForEdit(), formatting)
            : NoteEditorPlanner.PasteLines(address, from, to, payload.Lines, formatting);
        pasted = ApplyNotePlan(plan, payload.UndoLabel); return true;
    }

    private bool TryPasteOrderedNoteLiteral(TextDocument payload, out bool pasted)
    {
        pasted = false;
        if (!TryLiveNoteTarget(out _, out var address, out var display, out var start, out var end, allowTrackedLiteral: true)
            || !TryNotePoint(display, start, out var from) || !TryNotePoint(display, end, out var to)
            || !NoteContentInputAllowed(display.Model, from) || !NoteSelectionIsLiteral(display, start, end, from, to)
            || !DocumentNoteClipboardPastePlanner.TryGetLiteralParagraph(payload, _doc, display.Model, out var incoming)
            || incoming!.Runs.Count == 0) return true;
        var fragments = incoming.Runs.Select(run => new NoteLiteralFragment(run.Text, run.Formatting)).ToArray();
        pasted = ApplyNotePlan(TrackChangesEnabled
            ? NoteEditorPlanner.TrackedLiteralRuns(address, from, to, fragments, RevisionAuthor, _editingSession.RevisionDateXmlForEdit())
            : NoteEditorPlanner.LiteralRuns(address, from, to, fragments), "Paste note text");
        return true;
    }

    private void MaterializeEmptyNote(NoteStoryOwner owner, IReadOnlyList<string> lines)
    {
        var seed = _pendingRunFmt ?? ParagraphMarkFormatting.GetRawSeed(CurrentParagraph() ?? new Paragraph());
        var paragraphs = lines.Select(line => new Paragraph { MarkFormatting = seed, Runs = { new Run(line, seed) } }).ToArray();
        _bus.Execute(new NoteStoryEditCommand(owner.PrepareSplice(owner.RootContainer(), 0, 0, paragraphs)));
        ClearPendingFontFormatting(); PlaceNoteCaret(paragraphs[^1], lines[^1].Length); InvalidateLayoutAndVisual(); CaretMoved?.Invoke();
    }

    private bool NoteSelectionIsLiteral(KeyboardParagraph display, int start, int end, NoteTextPoint from, NoteTextPoint to)
    {
        if (start == end) return true;
        var selected = DocumentDisplaySelectionPlanner.Plan(BuildDisplaySelectionSpans(display), start, end);
        return selected.CanMutate && selected.WholeAtomicRuns.Count == 0
            && NoteLiteralEditPlanner.TryOffset(display.Model, from, out var rawStart)
            && NoteLiteralEditPlanner.TryOffset(display.Model, to, out var rawEnd)
            && selected.LiteralRanges.Sum(range => range.ModelLength) == rawEnd - rawStart;
    }

    private bool IsLiveNoteSelectionDeletionAvailable()
    {
        if (!TryLiveNoteTarget(out _, out var address, out var display, out var start, out var end) || start == end
            || !TryNotePoint(display, start, out var from) || !TryNotePoint(display, end, out var to)
            || !NoteContentInputAllowed(display.Model, from) || !NoteSelectionIsLiteral(display, start, end, from, to)) return false;
        return NoteEditorPlanner.Literal(address, from, to, "")?.IsAvailable == true;
    }

    private bool DeleteLiveNoteSelection()
    {
        if (!TryLiveNoteTarget(out _, out var address, out var display, out var start, out var end) || start == end
            || !TryNotePoint(display, start, out var from) || !TryNotePoint(display, end, out var to)
            || !NoteContentInputAllowed(display.Model, from) || !NoteSelectionIsLiteral(display, start, end, from, to)) return false;
        return ApplyNotePlan(NoteEditorPlanner.Literal(address, from, to, ""), "Delete note selection");
    }

    private bool ApplyNotePlan(NoteEditorPlan? plan, string label, Func<bool>? invocationCurrent = null)
    {
        if (plan is null || !plan.IsAvailable || invocationCurrent is not null && !invocationCurrent()) return false;
        NoteAnnotationCleanupPlanner.Execute(plan, _bus, label);
        ClearPendingFontFormatting(); PlaceNoteCaret(plan.CaretParagraph, plan.CaretSourceOffset, plan.CaretAtParagraphStart);
        InvalidateLayoutAndVisual(); CaretMoved?.Invoke(); return true;
    }

    private void PlaceInitialNoteCellCaret(Paragraph source, NoteReferenceMarkKind kind)
    {
        // Match fresh root-note opening: only the actual leading, matching, visible reference
        // contributes this initial display boundary. Raw zero has no after-mark affinity when
        // a cached atomic field follows, and must not borrow a later literal/control boundary.
        PlaceNoteCaret(source, 0, atStart: true);
        if (_cellCaret is not { } cell || source.Runs.FirstOrDefault() is not { } leading
            || leading.NoteReferenceMark != kind || leading.Text.Length != 0) return;
        var display = ResolveRunDisplayProjection(source, leading, 0, cell.TableBlock, isTableCell: true);
        if (!display.IsHidden && display.DisplayText.Length > 0)
            PlaceDisplaySelectionCaret(new(source, cell.TableBlock, cell.Row, cell.Col, cell.ParaIdx), display.DisplayText.Length);
    }

    private void PlaceNoteCaret(Paragraph source, int rawOffset, bool atStart = false)
    {
        if (HasRecursiveNoteTables() && TryPlaceNativeNoteParagraph(source, rawOffset, atStart)) return;
        KeyboardParagraph? target = null;
        for (var block = 0; block < _doc.Blocks.Count && target is null; block++)
        {
            if (ReferenceEquals(_doc.Blocks[block], source)) { target = new(source, block); break; }
            if (_doc.Blocks[block] is not Table table) continue;
            for (var row = 0; row < table.Rows.Count; row++)
            {
                var column = TableGridProjection.NormalizeGridSkip(table.Rows[row].GridBefore);
                foreach (var cell in table.Rows[row].Cells)
                {
                    var paragraph = cell.Paragraphs.IndexOf(source);
                    if (paragraph >= 0) { target = new(source, block, row, column, paragraph); break; }
                    column += TableGridProjection.NormalizeSpan(cell.GridSpan);
                }
                if (target is not null) break;
            }
        }
        if (target is null) return; // Nested-cell hit/caret paths need their own recursive native migration.
        var displayOffset = 0;
        if (!atStart)
        {
            var raw = 0; int? mapped = null; var spans = BuildDisplaySelectionSpans(target);
            foreach (var span in spans)
            {
                if (!span.IsAtomic && rawOffset >= raw && rawOffset <= raw + span.SourceRun.Text.Length
                    && TryLiteralDisplayBoundary(span.SourceRun,
                        ResolveRunDisplayProjection(source, span.SourceRun, span.SourceRunIndex, target.BlockIndex, target.RowIndex >= 0),
                        rawOffset - raw, out var local)) mapped = displayOffset + local;
                raw += span.SourceRun.Text.Length; displayOffset += span.DisplayText.Length;
            }
            displayOffset = mapped ?? (source.Runs.All(run => run.NoteReferenceMark is not null && run.Text.Length == 0) ? displayOffset : 0);
        }
        PlaceDisplaySelectionCaret(target, displayOffset);
    }
}
