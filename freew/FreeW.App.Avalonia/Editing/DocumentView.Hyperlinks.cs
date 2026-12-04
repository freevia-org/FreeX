using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Links;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Body/cell coordinates are display offsets. Header/footer coordinates are model-cache offsets.
    // Keep that distinction here, rather than routing a nonbody caret through CurrentParagraph().
    private sealed record HyperlinkParagraphTarget(Paragraph Paragraph, KeyboardParagraph? DisplayAddress,
        HfTarget? HeaderFooter, int Anchor, int Active, IReadOnlyList<DocumentRunDisplaySpan> Spans);

    internal bool CanEditHyperlinkTarget => ResolveHyperlinkParagraphTarget() is { } target
        && HyperlinkRangeIsEditable(target, Math.Min(target.Anchor, target.Active), Math.Max(target.Anchor, target.Active));

    internal bool CanEditExistingHyperlinkTarget => TryFindStoryHyperlink(out var target, out var from, out var to, out _)
        && HyperlinkRangeIsEditable(target, from, to);

    private sealed record HyperlinkTargetWitness(TextDocument Document, Paragraph Paragraph,
        object[] Owners, KeyboardParagraph? DisplayAddress, HfTarget? HeaderFooter,
        int Anchor, int Active, object? BlockControl, BookmarkBoundary[] Bookmarks, string[] BookmarkNames,
        HyperlinkRunWitness[] Runs);
    private sealed record HyperlinkRunWitness(Run Source, Run Frozen, string Display, bool Atomic, int[]? Boundaries);

    internal object? CaptureHyperlinkTargetWitness()
    {
        if (ResolveHyperlinkParagraphTarget() is not { } target
            || !HyperlinkRangeIsEditable(target, Math.Min(target.Anchor, target.Active), Math.Max(target.Anchor, target.Active))) return null;
        return new HyperlinkTargetWitness(_doc, target.Paragraph, HyperlinkOwners(target), target.DisplayAddress,
            target.HeaderFooter, target.Anchor, target.Active, target.Paragraph.BlockContentControl,
            target.Paragraph.BookmarkBoundaries.ToArray(), target.Paragraph.BookmarkNames.ToArray(),
            target.Spans.Select(span => new HyperlinkRunWitness(span.SourceRun,
                RevisionEditPlanner.CloneRunWithText(span.SourceRun, span.SourceRun.Text), span.DisplayText,
                span.IsAtomic, span.DisplayToModelBoundaries?.ToArray())).ToArray());
    }

    internal bool MatchesHyperlinkTargetWitness(object witness)
    {
        if (witness is not HyperlinkTargetWitness saved || !ReferenceEquals(saved.Document, _doc)
            || ResolveHyperlinkParagraphTarget() is not { } target || !ReferenceEquals(saved.Paragraph, target.Paragraph)
            || saved.DisplayAddress != target.DisplayAddress || !SameHyperlinkHeaderFooterAddress(saved.HeaderFooter, target.HeaderFooter)
            || saved.Anchor != target.Anchor || saved.Active != target.Active
            || !ReferenceEquals(saved.BlockControl, target.Paragraph.BlockContentControl)
            || !saved.Bookmarks.SequenceEqual(target.Paragraph.BookmarkBoundaries)
            || !saved.BookmarkNames.SequenceEqual(target.Paragraph.BookmarkNames)
            || !HyperlinkRangeIsEditable(target, Math.Min(target.Anchor, target.Active), Math.Max(target.Anchor, target.Active))) return false;
        var owners = HyperlinkOwners(target);
        if (saved.Owners.Length != owners.Length || saved.Owners.Where((owner, index) => !ReferenceEquals(owner, owners[index])).Any()
            || saved.Runs.Length != target.Spans.Count) return false;
        for (var index = 0; index < saved.Runs.Length; index++)
        {
            var before = saved.Runs[index]; var now = target.Spans[index]; var run = now.SourceRun; var frozen = before.Frozen;
            if (!ReferenceEquals(before.Source, run) || before.Display != now.DisplayText || before.Atomic != now.IsAtomic
                || !(before.Boundaries ?? []).SequenceEqual(now.DisplayToModelBoundaries ?? [])
                || frozen.Text != run.Text || frozen.Formatting != run.Formatting || frozen.StyleId != run.StyleId
                || HyperlinkOf(frozen) != HyperlinkOf(run) || frozen.NoteReferenceMark != run.NoteReferenceMark
                || frozen.Revision != run.Revision || frozen.RevisionAuthor != run.RevisionAuthor
                || frozen.RevisionDateXml != run.RevisionDateXml || frozen.CommentId != run.CommentId
                || frozen.FieldKind != run.FieldKind || frozen.FieldLocked != run.FieldLocked
                || frozen.FieldCodeVisible != run.FieldCodeVisible || !ReferenceEquals(frozen.ComplexField, run.ComplexField)
                || !ReferenceEquals(frozen.TableFormula, run.TableFormula) || !ReferenceEquals(frozen.CrossReference, run.CrossReference)
                || !ReferenceEquals(frozen.Citation, run.Citation) || !ReferenceEquals(frozen.Control, run.Control)
                || frozen.MoveRevisionId != run.MoveRevisionId || frozen.NestedRevision != run.NestedRevision
                || frozen.FormatRevision != run.FormatRevision) return false;
        }
        return true;
    }

    private static bool SameHyperlinkHeaderFooterAddress(HfTarget? left, HfTarget? right) =>
        left is { } a ? right is { } b && SameHfStory(a, b) && a.ParaIdx == b.ParaIdx
            && a.DisplaySectionIndex == b.DisplaySectionIndex : right is null;

    private object[] HyperlinkOwners(HyperlinkParagraphTarget target)
    {
        var owners = new List<object> { this, _doc, CommandOwnerEditor ?? this,
            CommandOwnerEditor?.Document ?? _doc, _doc.Blocks };
        if (target.HeaderFooter is { } hf && ResolveHfStore(hf) is { } store)
        {
            owners.Add(store);
            if (HeaderFooterDialogPlanner.GetSlot(store, hf.Slot) is { } story) owners.Add(story);
            if (hf.SourceAddress is { } address)
                foreach (var step in address.Container.Path) { owners.Add(step.Table); owners.Add(step.Row); owners.Add(step.Cell); }
        }
        else if (target.DisplayAddress is { RowIndex: >= 0 } cell && _doc.Blocks[cell.BlockIndex] is Table table)
        {
            owners.Add(table); owners.Add(table.Rows[cell.RowIndex]);
            if (GetCellModel(cell.BlockIndex, cell.RowIndex, cell.GridColumnIndex) is { } model) owners.Add(model);
        }
        return owners.ToArray();
    }

    private HyperlinkParagraphTarget? ResolveHyperlinkParagraphTarget()
    {
        try { return ResolveHyperlinkParagraphTargetCore(); }
        catch (HeaderFooterIntegrityException) { return null; }
    }

    private HyperlinkParagraphTarget? ResolveHyperlinkParagraphTargetCore()
    {
        if (HasBoundHistory && !IsBoundHistoryCurrent || CurrentFindNestedCueIsActive()
            || _shapeCaret is not null || SelectedCellRange is not null)
            return null;
        if (_hfCaret is { } hf)
        {
            var address = ResolveOrderedHfTarget(hf.Target);
            if (_hfSelectionAnchor is { } anchor && !SameHfStory(address, anchor.Target)) return null;
            var selection = NormalizedHfSelection();
            if (selection is { } range && range.Start.ParagraphIndex != range.End.ParagraphIndex)
                return null;
            if (selection is { } selected) address = HfTargetAt(address, selected.Start.ParagraphIndex);
            if (GetHfParagraph(address) is not { } paragraph) return null;
            var spans = paragraph.Runs.Select((run, index) =>
                new DocumentRunDisplaySpan(index, run, run.Text, IsDisplaySelectionAtomicRun(run))).ToArray();
            return new(paragraph, null, address, _hfSelectionAnchor?.Offset ?? hf.Offset, hf.Offset, spans);
        }
        if (TryResolveDisplaySelection(out var textSelection))
            return new(textSelection.Address.Model, textSelection.Address, null,
                textSelection.Anchor, textSelection.Active, BuildDisplaySelectionSpans(textSelection.Address));
        if (TryResolveCollapsedDisplayCaret(out var caret, out var offset))
            return new(caret.Model, caret, null, offset, offset, BuildDisplaySelectionSpans(caret));
        // Cross-paragraph/cross-cell/shape selections are not a license to edit a stale body caret.
        return null;
    }

    private bool HyperlinkTargetIsCurrent(HyperlinkParagraphTarget target) =>
        target.HeaderFooter is { } hf ? ReferenceEquals(GetHfParagraph(ResolveOrderedHfTarget(hf)), target.Paragraph)
        : target.DisplayAddress is { } address && ReferenceEquals(address.RowIndex < 0
            ? address.BlockIndex >= 0 && address.BlockIndex < _doc.Blocks.Count
                ? _doc.Blocks[address.BlockIndex] as Paragraph : null
            : GetCellParagraph(address.BlockIndex, address.RowIndex, address.GridColumnIndex, address.ParagraphIndex), target.Paragraph);

    private bool HyperlinkRangeIsEditable(HyperlinkParagraphTarget target, int from, int to)
    {
        var length = target.Spans.Sum(span => span.DisplayText.Length);
        if (IsEditingLocked || !HyperlinkTargetIsCurrent(target) || from < 0 || to < from || to > length
            || ContentControlInteractionPlanner.IsBlockContentControlLocked(target.Paragraph.BlockContentControl)) return false;
        if (target.DisplayAddress is { RowIndex: >= 0 } cell
            && !CellFontOwnerIsEditable(cell.BlockIndex, cell.RowIndex, cell.GridColumnIndex)) return false;
        if (target.HeaderFooter is { } hf && !HfEditIsAllowed(hf, from, to, mayRemoveControls: false)) return false;
        if (from != to)
        {
            var plan = DocumentDisplaySelectionPlanner.Plan(target.Spans, from, to);
            // Linking cached field text is not a request to replace the field, even when fully selected.
            return plan.CanMutate && plan.WholeAtomicRuns.Count == 0 && CanDeleteDisplaySelection(target.Paragraph, plan);
        }
        if (!TryHyperlinkInsertionBoundary(target, from, out var literal, out _, out var boundary)) return false;
        var prototype = HyperlinkInsertionPrototype(target, literal, boundary);
        return (target.HeaderFooter is not { } header || HfTypingIsAllowed(header, from))
            && (prototype.Control is null
                || ContentControlInteractionPlanner.CanEditContentControlText(prototype, RestrictEditingPolicy))
            && prototype.MoveRevisionId is null;
    }

    private static bool TryHyperlinkInsertionBoundary(HyperlinkParagraphTarget target, int offset,
        out DocumentRunDisplaySpan? literal, out int modelOffset, out int runBoundary)
    {
        literal = null; modelOffset = 0; runBoundary = target.Paragraph.Runs.Count;
        var position = 0;
        foreach (var span in target.Spans)
        {
            var end = position + span.DisplayText.Length;
            if (span.DisplayText.Length > 0 && position >= offset && runBoundary == target.Paragraph.Runs.Count)
                runBoundary = span.SourceRunIndex;
            if (span.IsAtomic && offset > position && offset < end) return false;
            if (!span.IsAtomic && span.DisplayText.Length > 0 && offset >= position && offset <= end)
            {
                var local = offset - position;
                if (span.DisplayToModelBoundaries is null && span.DisplayText.Length != span.SourceRun.Text.Length) return false;
                modelOffset = span.DisplayToModelBoundaries?[local] ?? local;
                if (modelOffset < 0 || SplitsDisplaySelectionSurrogate(span.SourceRun.Text, modelOffset)) return false;
                literal = span;
                return true;
            }
            position = end;
        }
        return offset >= 0 && offset <= position;
    }

    private static Run HyperlinkInsertionPrototype(HyperlinkParagraphTarget target,
        DocumentRunDisplaySpan? literal, int runBoundary)
    {
        if (literal is not null) return literal.SourceRun;
        var sourceOffset = target.Paragraph.Runs.Take(runBoundary).Sum(run => run.Text.Length);
        var position = 0;
        foreach (var run in target.Paragraph.Runs)
        {
            // Keep the real empty control's lock and revision authority in the eligibility check.
            if (position == sourceOffset && run.Text.Length == 0 && run.Control is not null
                && !StoryParagraphRunEditPlanner.IsAtomic(run)) return run;
            position += run.Text.Length;
        }
        return StoryParagraphRunEditPlanner.TypingRun(target.Paragraph, sourceOffset, string.Empty);
    }

    private static LinkInfo? HyperlinkOf(Run run) =>
        run.HyperlinkUrl is not null || run.HyperlinkAnchor is not null
            ? new(run.HyperlinkUrl, run.HyperlinkAnchor, run.HyperlinkTooltip) : null;

    private static void SetHyperlink(Run run, LinkInfo? link)
    {
        run.HyperlinkUrl = link?.Url;
        run.HyperlinkAnchor = link?.Anchor;
        run.HyperlinkTooltip = link?.Tooltip;
    }

    private static string HyperlinkRangeText(HyperlinkParagraphTarget target, int from, int to) =>
        string.Concat(target.Spans.Select(span => span.DisplayText))[from..to];

    private bool TryFindStoryHyperlink(out HyperlinkParagraphTarget target, out int from, out int to, out LinkInfo link)
    {
        target = ResolveHyperlinkParagraphTarget()!; from = to = 0; link = default;
        if (target is null) return false;
        var length = target.Spans.Sum(span => span.DisplayText.Length);
        if (length == 0) return false;
        var at = Math.Clamp(target.Anchor != target.Active ? Math.Min(target.Anchor, target.Active) : target.Active - 1, 0, length - 1);
        var starts = new int[target.Spans.Count + 1];
        for (var index = 0; index < target.Spans.Count; index++) starts[index + 1] = starts[index] + target.Spans[index].DisplayText.Length;
        for (var index = 0; index < target.Spans.Count; index++)
        {
            var span = target.Spans[index];
            if (at < starts[index] || at >= starts[index + 1]
                || HyperlinkOf(span.SourceRun) is not { HasTarget: true } current) continue;
            if (span.IsAtomic)
            {
                // Native HYPERLINK fields remain readable/followable. Their cached result is not
                // a literal mutation target; HyperlinkRangeIsEditable refuses edits separately.
                from = starts[index]; to = starts[index + 1]; link = current;
                return true;
            }
            var first = index; var last = index;
            while (first > 0 && !target.Spans[first - 1].IsAtomic && HyperlinkOf(target.Spans[first - 1].SourceRun) == current) first--;
            while (last + 1 < target.Spans.Count && !target.Spans[last + 1].IsAtomic && HyperlinkOf(target.Spans[last + 1].SourceRun) == current) last++;
            from = starts[first]; to = starts[last + 1]; link = current;
            return true;
        }
        return false;
    }

    private IReadOnlyList<(string? Url, string? Anchor, string? Tooltip)> StoryHyperlinksAtCaret()
    {
        if (ResolveHyperlinkParagraphTarget() is not { } target) return [];
        if (target.Anchor == target.Active)
            return TryFindStoryHyperlink(out _, out _, out _, out var link) ? [(link.Url, link.Anchor, link.Tooltip)] : [];
        var from = Math.Min(target.Anchor, target.Active); var to = Math.Max(target.Anchor, target.Active);
        var found = new List<(string?, string?, string?)>(); var seen = new HashSet<LinkInfo>(); var position = 0;
        foreach (var span in target.Spans)
        {
            var end = position + span.DisplayText.Length;
            if (Math.Min(to, end) > Math.Max(from, position)
                && HyperlinkOf(span.SourceRun) is { HasTarget: true } link && seen.Add(link)) found.Add((link.Url, link.Anchor, link.Tooltip));
            position = end;
        }
        return found;
    }

    private void InsertStoryHyperlink(string displayText, HyperlinkTarget parsedTarget)
    {
        if (ResolveHyperlinkParagraphTarget() is not { } target) return;
        var from = Math.Min(target.Anchor, target.Active); var to = Math.Max(target.Anchor, target.Active);
        if (!HyperlinkRangeIsEditable(target, from, to)) return;
        var link = new LinkInfo(parsedTarget.Url, parsedTarget.Anchor, null);
        if (from != to)
        {
            var replacement = !string.IsNullOrEmpty(displayText) && displayText != HyperlinkRangeText(target, from, to) ? displayText : null;
            ApplyStoryHyperlink(target, from, to, link, replacement, replacement is null ? to : from + replacement.Length);
            return;
        }
        var text = string.IsNullOrEmpty(displayText) ? parsedTarget.DisplayFallback : displayText;
        if (text.Length == 0 || !TryHyperlinkInsertionBoundary(target, from, out var literal, out var local, out var boundary)) return;
        var edited = DocumentModelCloner.CloneParagraph(target.Paragraph, RevisionClonePolicy.Preserve);
        // The literal's source index disambiguates offset zero AFTER a displayed zero-width note mark.
        var prototype = HyperlinkInsertionPrototype(target, literal, boundary);
        var insertion = DisplaySelectionInsertion(prototype, text, TrackChangesEnabled, RevisionAuthor,
            TrackChangesEnabled ? _editingSession.RevisionDateXmlForEdit() : null);
        insertion.Formatting = PendingFontFormattingForCurrentCaret(target.Paragraph, from) ?? prototype.Formatting;
        SetHyperlink(insertion, link);
        ApplyDisplayInsertion(edited, literal, local, boundary, insertion);
        CommitStoryHyperlink(target, edited, from, to, from + text.Length);
    }

    private void ApplyStoryHyperlink(HyperlinkParagraphTarget target, int from, int to, LinkInfo? link,
        string? replacementText, int caret)
    {
        if (!HyperlinkRangeIsEditable(target, from, to)) return;
        var selection = DocumentDisplaySelectionPlanner.Plan(target.Spans, from, to);
        if (!selection.CanMutate || selection.WholeAtomicRuns.Count != 0) return;
        var edited = DocumentModelCloner.CloneParagraph(target.Paragraph, RevisionClonePolicy.Preserve);
        var first = selection.LiteralRanges[0].Span.SourceRunIndex;
        var tracked = TrackChangesEnabled;
        var date = tracked && replacementText is not null ? _editingSession.RevisionDateXmlForEdit() : null;
        var replacements = new Dictionary<int, IReadOnlyList<Run>>();
        foreach (var slice in selection.LiteralRanges)
        {
            var source = slice.Span.SourceRun; var start = slice.ModelStart; var end = start + slice.ModelLength;
            var runs = new List<Run>();
            if (start > 0) runs.Add(RevisionEditPlanner.CloneRunWithText(source, source.Text[..start]));
            if (replacementText is null)
            {
                var covered = RevisionEditPlanner.CloneRunWithText(source, source.Text[start..end]);
                SetHyperlink(covered, link); runs.Add(covered);
            }
            else
            {
                if (slice.Span.SourceRunIndex == first)
                {
                    var insertion = DisplaySelectionInsertion(source, replacementText, tracked, RevisionAuthor, date);
                    SetHyperlink(insertion, link); runs.Add(insertion);
                }
                if (tracked)
                {
                    var removed = new Paragraph();
                    removed.Runs.Add(RevisionEditPlanner.CloneRunWithText(source, source.Text[start..end]));
                    RevisionEditPlanner.DeleteRangeAsRevision(removed, 0, slice.ModelLength, RevisionAuthor, date);
                    runs.AddRange(removed.Runs);
                }
            }
            if (end < source.Text.Length) runs.Add(RevisionEditPlanner.CloneRunWithText(source, source.Text[end..]));
            // Renaming text does not delete a content-control owner merely because its last literal
            // moved into another selected run. Preserve its empty anchor, including delete locks.
            if (source.Control is not null && !runs.Any(run => ReferenceEquals(run.Control, source.Control)))
                runs.Add(RevisionEditPlanner.CloneRunWithText(source, string.Empty));
            // Plan each original run independently: the planner may coalesce compatible runs.
            // Feeding several original indices into successively coalesced paragraphs would shift them.
            var single = new Paragraph();
            single.Runs.Add(source);
            var plan = StoryParagraphRunEditPlanner.PlanReplaceRuns(single, 0, 1, runs);
            if (plan is null) return;
            replacements.Add(slice.Span.SourceRunIndex, plan.Runs);
        }
        var rebuilt = new List<Run>();
        var boundaries = new int[target.Paragraph.Runs.Count + 1];
        for (var index = 0; index < target.Paragraph.Runs.Count; index++)
        {
            boundaries[index] = rebuilt.Count;
            if (replacements.TryGetValue(index, out var runs)) rebuilt.AddRange(runs);
            else rebuilt.Add(RevisionEditPlanner.CloneRunWithText(target.Paragraph.Runs[index], target.Paragraph.Runs[index].Text));
        }
        boundaries[^1] = rebuilt.Count;
        edited.Runs.Clear();
        edited.Runs.AddRange(rebuilt);
        edited.BookmarkBoundaries.Clear();
        edited.BookmarkBoundaries.AddRange(target.Paragraph.BookmarkBoundaries.Select(boundary => boundary with
        { RunIndex = boundaries[Math.Clamp(boundary.RunIndex, 0, target.Paragraph.Runs.Count)] }));
        CommitStoryHyperlink(target, edited, from, to, caret);
    }

    private void CommitStoryHyperlink(HyperlinkParagraphTarget target, Paragraph edited, int from, int to, int caret)
    {
        if (!HyperlinkRangeIsEditable(target, from, to)) return;
        var plan = new StoryParagraphRunEditPlan(edited.Runs.ToArray(), edited.BookmarkBoundaries.ToArray(), from, to, caret);
        if (target.HeaderFooter is { } hf)
        {
            RunTextGesture("Edit hyperlink", () => HfApplyRunEdit(hf, plan));
            Focus();
            return;
        }
        if (target.DisplayAddress is not { } address) return;
        void Rebuild(Paragraph paragraph)
        {
            if (!ReferenceEquals(paragraph, target.Paragraph)) throw new InvalidOperationException("The hyperlink paragraph owner changed.");
            plan.ApplyTo(paragraph);
        }
        IDocumentCommand command = address.RowIndex < 0
            ? new ReplaceParagraphRunsCommand(address.BlockIndex, Rebuild)
            : new ReplaceCellParagraphRunsCommand(address.BlockIndex, address.RowIndex, address.GridColumnIndex, address.ParagraphIndex, Rebuild);
        ExecuteTextEditWithCaretHistory(command, () => { ClearPendingFontFormatting(); PlaceDisplaySelectionCaret(address, caret); });
        Focus();
    }
}
