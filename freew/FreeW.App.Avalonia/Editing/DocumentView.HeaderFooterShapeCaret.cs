using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Free.Shared.Ribbon;
using Free.Shared.Shell;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Presentation.ContextMenus;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

/// <summary>Source coordinates in an HF textbox. This information is never a BODY drawing tuple.</summary>
public readonly record struct HeaderFooterShapeTextCaretInfo(ShapeTextSourceTarget SourceTarget,
    int PhysicalPageIndex, int DisplaySectionIndex, StoryHeaderFooterSlot Slot, int ParagraphIndex,
    int RunIndex, int Offset, int ParagraphOffset)
{ public bool PreferFollowingLine { get; init; } }

public sealed partial class DocumentView
{
    // Only canonical data and a binding token enter TextCaretState/history. Geometry and native
    // renderer references are deliberately absent; the live recipient resolves fresh instances.
    private sealed record HeaderFooterShapeCaretState(ShapeTextSourceTarget Target, int PageIndex,
        int DisplaySectionIndex, StoryHeaderFooterSlot Slot, int ParagraphIndex, Paragraph Source,
        int Offset, object Binding, bool PreferFollowingLine = true);
    private HeaderFooterShapeCaretState? _headerFooterShapeCaret;
    private HeaderFooterShapeCaretState? _headerFooterShapeAnchor;
    // Recognized geometry without an admitted source paragraph must never arm hidden BODY input.
    // Virtual empty-textbox caret/first-paragraph creation remains a separate follow-through.
    private ShapeTextSourceTarget? _blockedHeaderFooterShapeInput;
    private object? _blockedHeaderFooterShapeBinding;
    private bool HasHeaderFooterShapeCaretDomain => _headerFooterShapeCaret is { } caret
        && ReferenceEquals(caret.Binding, _caretBindingIdentity)
        || _blockedHeaderFooterShapeInput is not null && ReferenceEquals(_blockedHeaderFooterShapeBinding, _caretBindingIdentity);

    public HeaderFooterShapeTextCaretInfo? HeaderFooterShapeCaretInfo
    {
        get
        {
            var caret = _headerFooterShapeCaret;
            if (!HeaderFooterShapeCaretCurrent(caret) || !TryHeaderFooterShapePoint(caret!.Source, caret.Offset, out var point)) return null;
            return new(caret.Target, caret.PageIndex, caret.DisplaySectionIndex, caret.Slot,
                caret.ParagraphIndex, point.RunIndex, point.Offset, caret.Offset) { PreferFollowingLine = caret.PreferFollowingLine };
        }
    }

    private void ClearHeaderFooterShapeCaret()
    {
        _headerFooterShapeCaret = _headerFooterShapeAnchor = null;
        _blockedHeaderFooterShapeInput = null; _blockedHeaderFooterShapeBinding = null;
    }
    private bool HeaderFooterShapeCaretCurrent([NotNullWhen(true)] HeaderFooterShapeCaretState? caret) => caret is not null
        && ReferenceEquals(caret.Binding, _caretBindingIdentity) && ReferenceEquals(caret.Target.Document, _doc)
        && ReferenceEquals(_doc, CommandSourceDocument) && (!HasBoundHistory || IsBoundHistoryCurrent)
        && (!_hasOpenDocumentBinding || _documentViewLease?.IsCurrent == true && IsSharedDocumentBindingCurrent)
        && caret.Target.IsCurrent
        && ReferenceEquals(caret.Target.Shape.TextParagraphs.ElementAtOrDefault(caret.ParagraphIndex), caret.Source)
        && TryHeaderFooterShapePoint(caret.Source, caret.Offset, out _);

    private void EnsureHeaderFooterShapeLayout()
    {
        if (HeaderFooterShapeLayoutIsCurrent) return;
        var width = Bounds.Width > 0 && double.IsFinite(Bounds.Width) ? Bounds.Width : FallbackWidth;
        var height = Bounds.Height > 0 && double.IsFinite(Bounds.Height) ? Bounds.Height : 1400;
        // Use the normal toolkit pass, preserving the host's arranged rectangle. A private Relayout
        // alone cannot make public geometry current while Measure/Arrange remains invalid.
        InvalidateMeasure(); Measure(new Size(width, double.PositiveInfinity));
        Arrange(new Rect(Bounds.Position, new Size(width, height)));
    }

    public bool PlaceCaretInHeaderFooterShape(ShapeTextSourceTarget source, int physicalPageIndex,
        int paragraphIndex, int paragraphOffset)
    {
        var document = _doc; var binding = _caretBindingIdentity;
        if (!ReferenceEquals(source.Document, document) || !source.IsCurrent) return false;
        EnsureHeaderFooterShapeLayout();
        if (!ReferenceEquals(document, _doc) || !ReferenceEquals(binding, _caretBindingIdentity)
            || !TryGetHeaderFooterShapeRenderInstance(source, physicalPageIndex, out var instance)) return false;
        return PlaceHeaderFooterShapeCaret(instance, paragraphIndex, paragraphOffset, extend: false);
    }

    private bool PlaceHeaderFooterShapeCaret(HeaderFooterShapeRenderInstance instance, int paragraphIndex,
        int offset, bool extend, HeaderFooterShapeCaretStop? visualStop = null)
    {
        if (!IsHeaderFooterShapeRenderInstanceCurrent(instance)
            || instance.SourceTarget.Shape.TextParagraphs.ElementAtOrDefault(paragraphIndex) is not { } paragraph
            || !TryHeaderFooterShapePoint(paragraph, offset, out var point)
            || !instance.CaretStops.Any(stop => stop.ParagraphIndex == paragraphIndex && stop.RunIndex == point.RunIndex && stop.Offset == point.Offset)) return false;
        var matchingStops = instance.CaretStops.Where(stop => stop.ParagraphIndex == paragraphIndex
            && stop.RunIndex == point.RunIndex && stop.Offset == point.Offset).ToArray();
        var visibleStops = matchingStops.Where(stop => HeaderFooterShapeCaretVisible(instance, stop)).ToArray();
        if (visibleStops.Length == 0) return false;
        var chosenStop = visualStop ?? visibleStops[^1];
        if (!visibleStops.Contains(chosenStop)) return false;
        var anchor = extend && HeaderFooterShapeCaretCurrent(_headerFooterShapeAnchor)
            && SameHeaderFooterShape(_headerFooterShapeAnchor!.Target, instance.SourceTarget)
            && _headerFooterShapeAnchor.PageIndex == instance.PhysicalPageIndex ? _headerFooterShapeAnchor : null;
        ClearRevisionNavigationRegions();
        _selectionAnchor = _caret; _shapeSelectionAnchor = null; _activeShapeTextChildPath = null;
        var caret = new HeaderFooterShapeCaretState(instance.SourceTarget, instance.PhysicalPageIndex,
            instance.DisplaySectionIndex, instance.Slot, paragraphIndex, paragraph, offset, _caretBindingIdentity,
            matchingStops[^1].Equals(chosenStop));
        _headerFooterShapeCaret = caret; _headerFooterShapeAnchor = anchor ?? caret;
        InvalidateVisual(); CaretMoved?.Invoke();
        return ReferenceEquals(_headerFooterShapeCaret, caret) && HeaderFooterShapeCaretCurrent(caret);
    }

    private static bool SameHeaderFooterShape(ShapeTextSourceTarget first, ShapeTextSourceTarget second) =>
        ReferenceEquals(first.Document, second.Document) && ReferenceEquals(first.AnchorParagraph, second.AnchorParagraph)
        && ReferenceEquals(first.AnchorRun, second.AnchorRun) && ReferenceEquals(first.Shape, second.Shape)
        && first.ChildPath.SequenceEqual(second.ChildPath);

    private static bool TryHeaderFooterShapePoint(Paragraph paragraph, int raw, out StoryParagraphRangePoint point)
    {
        point = default;
        if (raw < 0 || raw > paragraph.PlainText.Length) return false;
        if (paragraph.Runs.Count == 0) return raw == 0;
        var position = 0;
        for (var index = 0; index < paragraph.Runs.Count; index++)
        {
            var run = paragraph.Runs[index]; var end = position + run.Text.Length;
            if (raw <= end)
            {
                var local = raw - position;
                if (local > 0 && local < run.Text.Length && (StoryParagraphRunEditPlanner.IsAtomic(run)
                    || char.IsHighSurrogate(run.Text[local - 1]) && char.IsLowSurrogate(run.Text[local]))) return false;
                point = new(run, index, local, StoryParagraphRunEditPlanner.IsAtomic(run) && local == run.Text.Length);
                return true;
            }
            position = end;
        }
        return false;
    }

    private bool TryGetHeaderFooterShapeCaretRect(out Rect rect)
    {
        rect = default;
        if (!HeaderFooterShapeCaretCurrent(_headerFooterShapeCaret)
            || !TryGetHeaderFooterShapeRenderInstance(_headerFooterShapeCaret!.Target, _headerFooterShapeCaret.PageIndex, out var instance)
            || !TryHeaderFooterShapePoint(_headerFooterShapeCaret.Source, _headerFooterShapeCaret.Offset, out var point)) return false;
        var stops = instance.CaretStops.Where(stop => stop.ParagraphIndex == _headerFooterShapeCaret.ParagraphIndex
            && stop.RunIndex == point.RunIndex && stop.Offset == point.Offset).ToArray();
        if (stops.Length == 0) return false;
        var selected = _headerFooterShapeCaret.PreferFollowingLine ? stops[^1] : stops[0];
        if (!HeaderFooterShapeCaretVisible(instance, selected)) return false;
        rect = selected.Rect; return true;
    }

    private (DocumentTextNavigationPosition Position, HeaderFooterShapeCaretStop? Stop) HeaderFooterShapeLineEdge(
        HeaderFooterShapeCaretState caret, HeaderFooterShapeRenderInstance instance, bool start)
    {
        var unchanged = new DocumentTextNavigationPosition(caret.ParagraphIndex, caret.Offset);
        if (!TryHeaderFooterShapePoint(caret.Source, caret.Offset, out var point)) return (unchanged, null);
        var matches = instance.CaretStops.Where(stop => stop.ParagraphIndex == caret.ParagraphIndex && stop.RunIndex == point.RunIndex && stop.Offset == point.Offset).ToArray();
        if (matches.Length == 0) return (unchanged, null);
        var current = caret.PreferFollowingLine ? matches[^1] : matches[0];
        var line = instance.CaretStops.Where(stop => stop.LineIndex == current.LineIndex && stop.ParagraphIndex == caret.ParagraphIndex)
            .Select(stop => (Position: new DocumentTextNavigationPosition(stop.ParagraphIndex,
                caret.Target.Shape.TextParagraphs[stop.ParagraphIndex].Runs.Take(stop.RunIndex).Sum(run => run.Text.Length) + stop.Offset), Stop: stop))
            .OrderBy(item => item.Position.ParagraphIndex).ThenBy(item => item.Position.Offset).ToArray();
        var edge = start ? line[0] : line[^1];
        return (edge.Position, edge.Stop);
    }

    private bool TryHeaderFooterShapeHit(Point point, bool extend)
    {
        EnsureHeaderFooterShapeLayout();
        foreach (var paint in _headerFooterShapePaint.OrderBy(item => item.BehindText ? 0 : 1).ThenBy(item => item.ZOrder).Reverse())
        {
            // A watermark behind BODY text is only directly hit while the user is already editing
            // HF content; normal BODY clicks must retain their ordinary text route.
            if (paint.BehindText && _hfCaret is null && !HasHeaderFooterShapeCaretDomain) continue;
            foreach (var instance in paint.Instances.Reverse())
            {
            if (!IsHeaderFooterShapeRenderInstanceCurrent(instance) || !instance.Clip.Contains(point)
                || !HeaderFooterShapePolygonContains(instance.TextClipCorners, point)) continue;
            var stops = instance.CaretStops.OrderBy(stop => HeaderFooterShapeStopDistance(stop.Quad, point)).ToArray();
            foreach (var stop in stops)
            {
                if (instance.SourceTarget.Shape.TextParagraphs.ElementAtOrDefault(stop.ParagraphIndex) is not { } paragraph) continue;
                var raw = paragraph.Runs.Take(stop.RunIndex).Sum(run => run.Text.Length) + stop.Offset;
                if (PlaceHeaderFooterShapeCaret(instance, stop.ParagraphIndex, raw, extend, stop)) return true;
            }
            ClearHeaderFooterShapeCaret();
            _blockedHeaderFooterShapeInput = instance.SourceTarget; _blockedHeaderFooterShapeBinding = _caretBindingIdentity;
            return true; // Recognized but unsupported/empty HF geometry never arms BODY input.
            }
        }
        return false;
    }

    private bool TryHandleHeaderFooterShapeKey(KeyEventArgs args)
    {
        if (!HasHeaderFooterShapeCaretDomain) return false;
        var command = (args.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        if (command && args.Key == Key.Z) { if ((args.KeyModifiers & KeyModifiers.Shift) != 0) Redo(); else Undo(); return true; }
        if (command && args.Key == Key.Y) { Redo(); return true; }
        if (args.Key == Key.Escape) { ClearHeaderFooterShapeCaret(); InvalidateVisual(); CaretMoved?.Invoke(); return true; }
        if (args.Key == Key.Back || args.Key == Key.Delete)
        {
            if (command || (args.KeyModifiers & KeyModifiers.Alt) != 0)
                RunTextGesture("Delete shape word", () => DeleteHeaderFooterShapeWord(args.Key == Key.Back, (args.KeyModifiers & KeyModifiers.Meta) != 0));
            else if (args.Key == Key.Back) Backspace(); else DeleteForward();
            return true;
        }
        if (args.Key == Key.Enter) { InsertParagraphBreak(); return true; }
        if (args.Key == Key.Tab) { if ((args.KeyModifiers & KeyModifiers.Shift) == 0) InsertText("\t"); return true; }
        if (AvaloniaKeyModifiersMapper.FromAvalonia(args.KeyModifiers, KeyModifierMetaPolicy.AsControl) == FreeKeyModifiers.Control)
        {
            // The shell's existing event pins this exact editor through asynchronous clipboard I/O.
            // Consume here so neither the BODY key handler nor the window bubble dispatches twice.
            if (args.Key == Key.A) { TrySelectAllHeaderFooterShapeText(); return true; }
            var clipboardCommand = args.Key switch
            {
                Key.C => FreeWContextMenuPlanner.EditorCopy,
                Key.X => FreeWContextMenuPlanner.EditorCut,
                Key.V => FreeWContextMenuPlanner.EditorPaste,
                _ => null,
            };
            if (clipboardCommand is not null)
            {
                ContextMenuCommandRequested?.Invoke(new RibbonCommandId(clipboardCommand));
                return true;
            }
        }
        if (args.Key == Key.V
            && AvaloniaKeyModifiersMapper.FromAvalonia(args.KeyModifiers, KeyModifierMetaPolicy.AsControl)
                == (FreeKeyModifiers.Control | FreeKeyModifiers.Shift))
        {
            ContextMenuCommandRequested?.Invoke(new RibbonCommandId("freew.paste-plain"));
            return true;
        }
        // Other modified clipboard shortcuts and full font command wiring stay consumed until they have
        // their exact shell routes; none may act on a hidden BODY selection or become ordinary Paste.
        if (command && (args.Key is Key.A or Key.C or Key.X or Key.V or Key.B or Key.I or Key.U)) return true;
        var plan = DocumentTextNavigationPlanner.Plan(ToEditorInputKey(args.Key),
            (args.KeyModifiers & KeyModifiers.Control) != 0, (args.KeyModifiers & KeyModifiers.Meta) != 0,
            (args.KeyModifiers & KeyModifiers.Alt) != 0, (args.KeyModifiers & KeyModifiers.Shift) != 0);
        if (plan.Intent != DocumentTextNavigationIntent.None)
        {
            if (HeaderFooterShapeCaretCurrent(_headerFooterShapeCaret))
            {
                var caret = _headerFooterShapeCaret!;
                EnsureHeaderFooterShapeLayout();
                var position = DocumentTextNavigationPlanner.Move(caret.Target.Shape.TextParagraphs.Select(paragraph => paragraph.PlainText).ToArray(),
                    new(caret.ParagraphIndex, caret.Offset), plan.Intent);
                if (!plan.ExtendSelection && (plan.Intent is DocumentTextNavigationIntent.PreviousCharacter or DocumentTextNavigationIntent.NextCharacter)
                    && HeaderFooterShapeRange(out var low, out var high) && (low.ParagraphIndex != high.ParagraphIndex || low.Offset != high.Offset))
                {
                    var edge = plan.Intent == DocumentTextNavigationIntent.PreviousCharacter ? low : high;
                    position = new(edge.ParagraphIndex, edge.Offset);
                }
                if (TryGetHeaderFooterShapeRenderInstance(caret.Target, caret.PageIndex, out var instance))
                {
                    HeaderFooterShapeCaretStop? visualStop = null;
                    if (plan.Intent is DocumentTextNavigationIntent.LineStart or DocumentTextNavigationIntent.LineEnd)
                    {
                        var edge = HeaderFooterShapeLineEdge(caret, instance, plan.Intent == DocumentTextNavigationIntent.LineStart);
                        position = edge.Position; visualStop = edge.Stop;
                    }
                    PlaceHeaderFooterShapeCaret(instance, position.ParagraphIndex, position.Offset, plan.ExtendSelection, visualStop);
                }
            }
            return true;
        }
        if (args.Key is Key.Up or Key.Down)
        {
            if (HeaderFooterShapeCaretCurrent(_headerFooterShapeCaret) && TryGetHeaderFooterShapeCaretRect(out var rect)
                && TryGetHeaderFooterShapeRenderInstance(_headerFooterShapeCaret!.Target, _headerFooterShapeCaret.PageIndex, out var instance))
            {
                if (!TryHeaderFooterShapePoint(_headerFooterShapeCaret.Source, _headerFooterShapeCaret.Offset, out var sourcePoint)) return true;
                var currentStop = instance.CaretStops.FirstOrDefault(stop => stop.ParagraphIndex == _headerFooterShapeCaret.ParagraphIndex
                    && stop.RunIndex == sourcePoint.RunIndex && stop.Offset == sourcePoint.Offset);
                // Screen-Y navigation is admitted only for upright horizontal text. Rotation/vertical
                // motion needs a text-axis planner, not an AABB guess; pointer and logical arrows remain available.
                if (Math.Abs(currentStop.Quad.TopRight.Y - currentStop.Quad.TopLeft.Y) > 0.000001
                    || currentStop.Quad.BottomLeft.Y <= currentStop.Quad.TopLeft.Y) return true;
                var down = args.Key == Key.Down;
                var candidate = instance.CaretStops.Where(stop => down ? stop.Rect.Center.Y > rect.Center.Y + rect.Height / 2
                    : stop.Rect.Center.Y < rect.Center.Y - rect.Height / 2)
                    .OrderBy(stop => HeaderFooterShapeStopDistance(stop.Quad, new Point(rect.Center.X, rect.Center.Y + (down ? rect.Height : -rect.Height))))
                    .ToArray();
                if (candidate.Length > 0 && instance.SourceTarget.Shape.TextParagraphs.ElementAtOrDefault(candidate[0].ParagraphIndex) is { } paragraph)
                    PlaceHeaderFooterShapeCaret(instance, candidate[0].ParagraphIndex,
                        paragraph.Runs.Take(candidate[0].RunIndex).Sum(run => run.Text.Length) + candidate[0].Offset,
                        (args.KeyModifiers & KeyModifiers.Shift) != 0);
            }
            return true;
        }
        return command || (args.KeyModifiers & KeyModifiers.Alt) != 0; // No unknown editor command may reach hidden BODY formatting.
    }

    private string HeaderFooterShapeSelectedText()
    {
        if (!HeaderFooterShapeRange(out var start, out var end)) return string.Empty;
        var parts = new List<string>();
        for (var index = start.ParagraphIndex; index <= end.ParagraphIndex; index++)
        {
            var paragraph = start.Target.Shape.TextParagraphs[index];
            var from = index == start.ParagraphIndex ? start.Offset : 0;
            var to = index == end.ParagraphIndex ? end.Offset : paragraph.PlainText.Length;
            parts.Add(paragraph.PlainText[from..to]);
        }
        return string.Join("\n", parts);
    }

    private (Paragraph Paragraph, int Offset)? HeaderFooterShapeFormattingProbe() =>
        HeaderFooterShapeRange(out var start, out _) ? (start.Source, start.Offset) : null;

    private bool HeaderFooterShapeRange(out HeaderFooterShapeCaretState start, out HeaderFooterShapeCaretState end)
    {
        start = end = _headerFooterShapeCaret!;
        if (!HeaderFooterShapeCaretCurrent(start)) return false;
        if (_headerFooterShapeAnchor is { } anchor)
        {
            if (!HeaderFooterShapeCaretCurrent(anchor) || !SameHeaderFooterShape(anchor.Target, start.Target)
                || anchor.PageIndex != start.PageIndex) return false;
            end = anchor;
            if (start.ParagraphIndex > end.ParagraphIndex || start.ParagraphIndex == end.ParagraphIndex && start.Offset > end.Offset)
                (start, end) = (end, start);
        }
        return true;
    }

    private bool HeaderFooterShapeCanWrite(HeaderFooterShapeCaretState start, HeaderFooterShapeCaretState end)
    {
        if (!_hasOpenDocumentBinding || _textStateRecipient is null || _documentViewLease?.IsCurrent != true
            || !IsSharedDocumentBindingCurrent || HasLiveNoteBinding
            || !HeaderFooterShapeCaretCurrent(start) || !HeaderFooterShapeCaretCurrent(end)
            || !TryGetHeaderFooterShapeRenderInstance(start.Target, start.PageIndex, out _)) return false;
        for (var index = start.ParagraphIndex; index <= end.ParagraphIndex; index++)
        {
            var paragraph = start.Target.Shape.TextParagraphs[index];
            var from = index == start.ParagraphIndex ? start.Offset : 0;
            var to = index == end.ParagraphIndex ? end.Offset : paragraph.PlainText.Length;
            if (!start.Target.CanEditParagraph(index, paragraph, from, to)) return false;
        }
        if (!IsEditingLocked) return true;
        if (!RestrictEditingPolicy.IsFormFieldEditingOnly || start.ParagraphIndex != end.ParagraphIndex) return false;
        if (!TryHeaderFooterShapePoint(start.Source, start.Offset, out var point) || point.SourceRun?.Control is not { } control
            || !ContentControlInteractionPlanner.CanEditContentControlText(point.SourceRun!, RestrictEditingPolicy)) return false;
        var position = 0;
        foreach (var run in start.Source.Runs)
        {
            var next = position + run.Text.Length;
            if (next > start.Offset && position < end.Offset && !ReferenceEquals(run.Control, control)) return false;
            position = next;
        }
        return true;
    }

    private bool TryEditHeaderFooterShapeText(string text)
    {
        if (!HasHeaderFooterShapeCaretDomain) return false;
        EnsureHeaderFooterShapeLayout();
        if (HeaderFooterShapeRange(out var start, out var end))
        {
            var pending = start.ParagraphIndex == end.ParagraphIndex && start.Offset == end.Offset
                && text.Length > 0 && text.IndexOfAny(['\r', '\n']) < 0 ? PendingHeaderFooterShapeFontInsertion() : null;
            var applied = EditHeaderFooterShapeText(start, end, text,
                invocationCurrent: pending is null ? null : () => ReferenceEquals(_pendingFontFormatting, pending)
                    && HeaderFooterFontInsertionIsCurrent(pending.Target.HeaderFooterInsertion!),
                insertionFormatting: pending?.Formatting);
            if (applied && pending is not null && ReferenceEquals(_pendingFontFormatting, pending)) _pendingFontFormatting = null;
        }
        return true;
    }

    private bool EditHeaderFooterShapeText(HeaderFooterShapeCaretState start, HeaderFooterShapeCaretState end, string text,
        bool advancePastKeptText = false, Func<bool>? invocationCurrent = null, RunFormatting? insertionFormatting = null)
    {
        if (!HeaderFooterShapeCanWrite(start, end)) return false;
        var invocationCaret = _headerFooterShapeCaret; var invocationAnchor = _headerFooterShapeAnchor;
        bool IntentCurrent() => ReferenceEquals(invocationCaret, _headerFooterShapeCaret) && ReferenceEquals(invocationAnchor, _headerFooterShapeAnchor);
        if (start.ParagraphIndex != end.ParagraphIndex || text.IndexOfAny(['\r', '\n']) >= 0)
            return ReplaceHeaderFooterShapeRange(start, end, text, invocationCurrent);
        var source = start.Source; var from = start.Offset; var to = end.Offset;
        if (from == to && text.Length == 0) return false;
        if (StoryParagraphRunEditPlanner.PlanReplace(source, from, to, [new Run(string.Empty)]) is null) return false;
        var tracking = TrackChangesEnabled;
        var author = tracking ? RevisionAuthor : string.Empty;
        if (invocationCurrent is not null && !invocationCurrent()) return false;
        var date = tracking ? _editingSession.RevisionDateXmlForEdit() : null;
        if (invocationCurrent is not null && !invocationCurrent()) return false;
        if (!IntentCurrent() || !HeaderFooterShapeCanWrite(start, end)) return false;
        var affected = RunsInHeaderFooterShapeRange(source, from, to).ToArray();
        if (affected.Any(run => run.MoveRevisionId is not null || run.NestedRevision is not null
            || run.Revision != RevisionKind.None && (!tracking || !string.Equals(run.RevisionAuthor, author, StringComparison.Ordinal)))) return false;
        var inserted = text.Length == 0 ? Array.Empty<Run>() : new[] { StoryParagraphRunEditPlanner.TypingRun(source, from, text) };
        foreach (var run in inserted)
        {
            if (insertionFormatting is not null) run.Formatting = insertionFormatting;
            if (tracking) { run.Revision = RevisionKind.Inserted; run.RevisionAuthor = author; run.RevisionDateXml = date; }
        }
        StoryParagraphRunEditPlan? plan;
        if (!tracking || from == to)
            plan = StoryParagraphRunEditPlanner.PlanReplace(source, from, to, inserted);
        else
        {
            var clone = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
            var deletion = TextElementDeletionPlanner.Apply(clone, new(from, to - from), true, author, date);
            var typed = inserted.Length == 0 ? null : StoryParagraphRunEditPlanner.PlanReplace(clone, from, from, inserted);
            plan = new(typed?.Runs ?? clone.Runs.ToArray(), typed?.BookmarkBoundaries ?? clone.BookmarkBoundaries.ToArray(),
                from, to, inserted.Length > 0 ? from + text.Length : advancePastKeptText && deletion.KeptDeletedText
                    ? from + clone.PlainText.Length - (source.PlainText.Length - (to - from)) : deletion.CaretOffset);
        }
        if (plan is null || !IntentCurrent() || !HeaderFooterShapeCanWrite(start, end)
            || invocationCurrent is not null && !invocationCurrent()) return false;
        var command = new EditShapeTextParagraphCommand(start.Target, start.ParagraphIndex, source, plan);
        _bus.Execute(command);
        if (!command.IsApplied) return false;
        SetAcceptedHeaderFooterShapeCaret(start, start.ParagraphIndex, plan.CaretOffset);
        return true;
    }

    private static IEnumerable<Run> RunsInHeaderFooterShapeRange(Paragraph source, int start, int end)
    {
        var position = 0;
        foreach (var run in source.Runs)
        {
            var next = position + run.Text.Length;
            if (start == end ? start >= position && start <= next : end > position && start < next) yield return run;
            position = next;
        }
    }

    private bool TryDeleteHeaderFooterShapeText(bool backward)
    {
        if (!HasHeaderFooterShapeCaretDomain) return false;
        EnsureHeaderFooterShapeLayout();
        if (!HeaderFooterShapeRange(out var start, out var end)) return true;
        if (start.ParagraphIndex != end.ParagraphIndex || start.Offset != end.Offset) return TryEditHeaderFooterShapeText(string.Empty);
        var deletion = TextElementDeletionPlanner.Plan(start.Source.PlainText, start.Offset, backward);
        if (deletion is { } range)
        {
            return EditHeaderFooterShapeText(start with { Offset = range.Start }, start with { Offset = range.End }, string.Empty, advancePastKeptText: !backward);
        }
        var next = start.ParagraphIndex + (backward ? -1 : 1);
        if (next >= 0 && next < start.Target.Shape.TextParagraphs.Count)
        {
            var other = start.Target.Shape.TextParagraphs[next];
            var otherCaret = start with { ParagraphIndex = next, Source = other, Offset = backward ? other.PlainText.Length : 0 };
            ReplaceHeaderFooterShapeRange(backward ? otherCaret : start, backward ? start : otherCaret, string.Empty);
        }
        return true;
    }

    private void DeleteHeaderFooterShapeWord(bool backward, bool lineEdge)
    {
        EnsureHeaderFooterShapeLayout();
        if (!HeaderFooterShapeRange(out var start, out var end)) return;
        if (start.ParagraphIndex == end.ParagraphIndex && start.Offset == end.Offset)
        {
            var position = lineEdge && TryGetHeaderFooterShapeRenderInstance(start.Target, start.PageIndex, out var instance)
                ? HeaderFooterShapeLineEdge(start, instance, backward).Position
                : DocumentTextNavigationPlanner.Move(start.Target.Shape.TextParagraphs.Select(paragraph => paragraph.PlainText).ToArray(),
                    new(start.ParagraphIndex, start.Offset), backward ? DocumentTextNavigationIntent.PreviousWord : DocumentTextNavigationIntent.NextWordStart);
            var paragraph = start.Target.Shape.TextParagraphs[position.ParagraphIndex];
            end = start with { ParagraphIndex = position.ParagraphIndex, Source = paragraph, Offset = position.Offset };
            if (start.ParagraphIndex > end.ParagraphIndex || start.ParagraphIndex == end.ParagraphIndex && start.Offset > end.Offset)
                (start, end) = (end, start);
        }
        EditHeaderFooterShapeText(start, end, string.Empty, advancePastKeptText: !backward);
    }

    private bool TrySplitHeaderFooterShapeText()
    {
        if (!HasHeaderFooterShapeCaretDomain) return false;
        EnsureHeaderFooterShapeLayout();
        if (HeaderFooterShapeRange(out var start, out var end)) ReplaceHeaderFooterShapeRange(start, end, "\n");
        return true;
    }

    private bool ReplaceHeaderFooterShapeRange(HeaderFooterShapeCaretState start, HeaderFooterShapeCaretState end, string text,
        Func<bool>? invocationCurrent = null)
    {
        if (!HeaderFooterShapeCanWrite(start, end) || !TryHeaderFooterShapePoint(start.Source, start.Offset, out var from)
            || !TryHeaderFooterShapePoint(end.Source, end.Offset, out var to)) return false;
        var shape = start.Target.Shape;
        for (var index = 0; index < shape.TextParagraphs.Count; index++)
            if (!start.Target.CanEditParagraph(index, shape.TextParagraphs[index], 0, shape.TextParagraphs[index].PlainText.Length)) return false;
        var slice = shape.TextParagraphs.Skip(start.ParagraphIndex).Take(end.ParagraphIndex - start.ParagraphIndex + 1).ToArray();
        var tracking = TrackChangesEnabled;
        StoryParagraphRangeEditPlan plan;
        if (tracking)
        {
            var document = _doc; var binding = _caretBindingIdentity; var bus = _bus;
            var invocationCaretState = CaptureTextCaretState(); var generation = _clipboardModelGeneration;
            var paragraphs = shape.TextParagraphs.ToArray();
            var witnesses = slice.Select(source => new StructuralRevisionSourceWitness(source)).ToArray();
            bool Current() => ReferenceEquals(document, _doc) && ReferenceEquals(binding, _caretBindingIdentity)
                && ReferenceEquals(bus, _bus) && generation == _clipboardModelGeneration && SameClipboardCaret(invocationCaretState, CaptureTextCaretState())
                && TrackChangesEnabled == tracking && HeaderFooterShapeCanWrite(start, end)
                && (invocationCurrent is null || invocationCurrent())
                && paragraphs.SequenceEqual(shape.TextParagraphs, ReferenceEqualityComparer.Instance)
                && witnesses.All(witness => witness.IsCurrent)
                && paragraphs.Select((paragraph, index) => start.Target.CanEditParagraph(index, paragraph, 0, paragraph.PlainText.Length)).All(allowed => allowed);
            var author = RevisionAuthor;
            if (!Current()) return false;
            plan = StoryParagraphRangeEditPlanner.Plan(slice, from, to, text, trackRevisions: tracking, revisionAuthor: author);
            if (plan.Outcome != StoryParagraphRangeEditOutcome.Planned || !Current()) return false;
            var date = _editingSession.RevisionDateXmlForEdit();
            if (!Current()) return false;
            plan = StoryParagraphRangeEditPlanner.Plan(slice, from, to, text, trackRevisions: tracking,
                revisionAuthor: author, revisionDateXml: date);
            if (plan.Outcome != StoryParagraphRangeEditOutcome.Planned || !Current()) return false;
        }
        else plan = StoryParagraphRangeEditPlanner.Plan(slice, from, to, text);
        if (plan.Outcome != StoryParagraphRangeEditOutcome.Planned || !HeaderFooterShapeCanWrite(start, end)) return false;
        var replacement = shape.TextParagraphs.Take(start.ParagraphIndex).Concat(plan.Paragraphs)
            .Concat(shape.TextParagraphs.Skip(end.ParagraphIndex + 1)).ToArray();
        var command = new ReplaceSourceBoundShapeTextParagraphsCommand(start.Target, replacement);
        if (invocationCurrent is not null && !invocationCurrent()) return false;
        _bus.Execute(command);
        if (!command.IsApplied) return false;
        SetAcceptedHeaderFooterShapeCaret(start, start.ParagraphIndex + plan.CaretParagraphIndex, plan.CaretTextOffset);
        return true;
    }

    private void SetAcceptedHeaderFooterShapeCaret(HeaderFooterShapeCaretState original, int paragraphIndex, int offset)
    {
        if (!ReferenceEquals(original.Binding, _caretBindingIdentity) || !original.Target.IsCurrent
            || original.Target.Shape.TextParagraphs.ElementAtOrDefault(paragraphIndex) is not { } paragraph) return;
        _headerFooterShapeCaret = original with { ParagraphIndex = paragraphIndex, Source = paragraph, Offset = offset };
        _headerFooterShapeAnchor = _headerFooterShapeCaret;
        InvalidateLayoutAndVisual();
    }

    private bool TryNavigateHeaderFooterShapeRevision(RevisionNavigationTarget navigation)
    {
        if (navigation.HeaderFooter is not { } route || navigation.Shape is not { } shape || !navigation.IsCurrent(_doc)) return false;
        var document = _doc; var binding = _caretBindingIdentity;
        if (ViewMode != DocumentViewMode.PrintLayout) ViewMode = DocumentViewMode.PrintLayout;
        EnsureHeaderFooterShapeLayout();
        if (!RevisionNavigationCurrent(navigation, document, binding)) return false;
        var instances = HeaderFooterShapeRenderInstances.Where(instance => instance.DisplaySectionIndex == route.SectionIndex
            && instance.Slot == route.Slot && ReferenceEquals(instance.SourceTarget.AnchorParagraph, shape.AnchorParagraph)
            && ReferenceEquals(instance.SourceTarget.AnchorRun, shape.AnchorRun) && ReferenceEquals(instance.SourceTarget.Shape, shape.Shape)
            && instance.SourceTarget.ChildPath.SequenceEqual(shape.ChildPath)).OrderBy(instance => instance.PhysicalPageIndex).ToArray();
        return instances.Length > 0 && ReferenceEquals(shape.Shape.TextParagraphs.ElementAtOrDefault(shape.ParagraphIndex), navigation.Paragraph)
            && PlaceHeaderFooterShapeCaret(instances[0], shape.ParagraphIndex, 0, false)
            && RevisionNavigationCurrent(navigation, document, binding);
    }

    private void DrawHeaderFooterShapeTextCaret(DrawingContext context)
    {
        if (!IsFocused || !HeaderFooterShapeRange(out var start, out var end)
            || !TryGetHeaderFooterShapeRenderInstance(start.Target, start.PageIndex, out var instance)) return;
        using var outer = context.PushClip(instance.Clip);
        using var shapeClip = context.PushGeometryClip(HeaderFooterShapePolygon(instance.TextClipCorners));
        if (start.ParagraphIndex == end.ParagraphIndex && start.Offset == end.Offset)
        {
            if (!TryHeaderFooterShapePoint(start.Source, start.Offset, out var point)) return;
            var stops = instance.CaretStops.Where(stop => stop.ParagraphIndex == start.ParagraphIndex && stop.RunIndex == point.RunIndex && stop.Offset == point.Offset).ToArray();
            if (stops.Length > 0)
            {
                var stop = start.PreferFollowingLine ? stops[^1] : stops[0];
                context.DrawGeometry(Brushes.Black, null, HeaderFooterShapePolygon(QuadPoints(stop.Quad)));
            }
            return;
        }
        foreach (var glyph in instance.Glyphs)
        {
            if (glyph.ParagraphIndex < start.ParagraphIndex || glyph.ParagraphIndex > end.ParagraphIndex) continue;
            var paragraph = start.Target.Shape.TextParagraphs[glyph.ParagraphIndex];
            var raw = paragraph.Runs.Take(glyph.RunIndex).Sum(run => run.Text.Length) + glyph.Offset;
            if (glyph.ParagraphIndex == start.ParagraphIndex && raw < start.Offset || glyph.ParagraphIndex == end.ParagraphIndex && raw >= end.Offset) continue;
            context.DrawGeometry(new SolidColorBrush(Color.FromArgb(80, 51, 153, 255)), null, HeaderFooterShapePolygon(QuadPoints(glyph.Quad)));
        }
    }

    // Visibility is the nonempty intersection of the actual transformed caret and both real clips.
    // An AABB overlap alone can admit an entirely clipped rotated stroke.
    private static bool HeaderFooterShapeCaretVisible(HeaderFooterShapeRenderInstance instance, HeaderFooterShapeCaretStop stop)
    {
        var polygon = ClipHeaderFooterShapePolygon(QuadPoints(stop.Quad), RectCorners(instance.Clip).ToArray());
        polygon = ClipHeaderFooterShapePolygon(polygon, instance.TextClipCorners);
        return Math.Abs(HeaderFooterShapePolygonArea(polygon)) > 0.000001;
    }

    private static Point[] ClipHeaderFooterShapePolygon(IReadOnlyList<Point> source, IReadOnlyList<Point> clip)
    {
        if (source.Count < 3 || clip.Count < 3) return [];
        var area = HeaderFooterShapePolygonArea(clip);
        if (!double.IsFinite(area) || Math.Abs(area) < 0.000001) return [];
        var sign = Math.Sign(area);
        var output = source.ToArray();
        for (var edge = 0; edge < clip.Count && output.Length > 0; edge++)
        {
            var first = clip[edge]; var second = clip[(edge + 1) % clip.Count];
            double Side(Point point) => sign * ((second.X - first.X) * (point.Y - first.Y) - (second.Y - first.Y) * (point.X - first.X));
            var input = output; var next = new List<Point>(); var previous = input[^1]; var previousSide = Side(previous);
            foreach (var point in input)
            {
                var side = Side(point); var inside = side >= 0; var previousInside = previousSide >= 0;
                if (inside != previousInside)
                {
                    var fraction = Math.Clamp(previousSide / (previousSide - side), 0, 1);
                    next.Add(new Point(previous.X + fraction * (point.X - previous.X), previous.Y + fraction * (point.Y - previous.Y)));
                }
                if (inside) next.Add(point);
                previous = point; previousSide = side;
            }
            output = next.ToArray();
        }
        return output;
    }

    private static double HeaderFooterShapePolygonArea(IReadOnlyList<Point> points)
    {
        var area = 0d;
        for (var index = 0; index < points.Count; index++)
        { var first = points[index]; var second = points[(index + 1) % points.Count]; area += first.X * second.Y - second.X * first.Y; }
        return area / 2;
    }

    private static IReadOnlyList<Point> QuadPoints(HeaderFooterShapeQuad quad) => [quad.TopLeft, quad.TopRight, quad.BottomRight, quad.BottomLeft];
    private static StreamGeometry HeaderFooterShapePolygon(IReadOnlyList<Point> points)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        context.BeginFigure(points[0], true);
        for (var index = 1; index < points.Count; index++) context.LineTo(points[index]);
        context.EndFigure(true); return geometry;
    }
    private static bool HeaderFooterShapePolygonContains(IReadOnlyList<Point> points, Point point)
    {
        var positive = false; var negative = false;
        for (var index = 0; index < points.Count; index++)
        {
            var first = points[index]; var second = points[(index + 1) % points.Count];
            var cross = (second.X - first.X) * (point.Y - first.Y) - (second.Y - first.Y) * (point.X - first.X);
            positive |= cross > 0.000001; negative |= cross < -0.000001;
        }
        return !(positive && negative);
    }
    private static double HeaderFooterShapeStopDistance(HeaderFooterShapeQuad quad, Point point)
    {
        var first = new Point((quad.TopLeft.X + quad.TopRight.X) / 2, (quad.TopLeft.Y + quad.TopRight.Y) / 2);
        var last = new Point((quad.BottomLeft.X + quad.BottomRight.X) / 2, (quad.BottomLeft.Y + quad.BottomRight.Y) / 2);
        var dx = last.X - first.X; var dy = last.Y - first.Y;
        var fraction = dx * dx + dy * dy > 0 ? Math.Clamp(((point.X - first.X) * dx + (point.Y - first.Y) * dy) / (dx * dx + dy * dy), 0, 1) : 0;
        var x = first.X + fraction * dx - point.X; var y = first.Y + fraction * dy - point.Y;
        return x * x + y * y;
    }
}
