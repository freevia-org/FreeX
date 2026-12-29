using Free.Shared.Ribbon;
using FreeW.App.Presentation.Proofing;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    internal IProofingSpellingProvider? SpellingProvider { get; init; }
    private readonly HashSet<string> _proofingReviewIgnoredRules = new(StringComparer.Ordinal);
    private readonly HashSet<(string RuleId, string ParagraphText, int Offset)> _proofingReviewIgnoredOccurrences = [];
    private GrammarCheckOptions _grammarOptions = GrammarCheckOptions.Default;

    /// <summary>Controls individual grammar rules in review, context menus and visual indicators.</summary>
    public GrammarCheckOptions GrammarOptions
    {
        get => _grammarOptions;
        set
        {
            _grammarOptions = value ?? GrammarCheckOptions.Default;
            InvalidateVisual();
        }
    }

    internal IProofingReviewHost CreateProofingReviewHost() => new ProofingReviewHost(this);

    internal void SetProofingReviewActive(bool active)
    {
        _proofingReviewActive = active;
        InvalidateVisual();
    }

    private bool _proofingReviewActive;

    internal void ResetProofingReviewState()
    {
        _proofingReviewIgnoredRules.Clear();
        _proofingReviewIgnoredOccurrences.Clear();
        _proofingReviewActive = false;
    }

    private ProofingReviewPosition ProofingReviewCaretPosition
    {
        get
        {
            var start = NormalizedSelection()?.Start ?? _caret;
            if (_nestedCaret is { } nested)
                return new ProofingReviewPosition(nested.Block, _nestedAnchor, NormalizeProofingAddress(nested.Address));
            if (_cellCaret is { } cell)
            {
                var position = _cellAnchor ?? cell;
                var row = ((Table)_doc.Blocks[position.TableBlock]).Rows[position.Row];
                var projected = TableGridProjection.At(row, position.Col);
                if (projected is { } p)
                    return new ProofingReviewPosition(position.TableBlock, position.Offset,
                        new TableParagraphAddress(position.Row, p.CellIndex, position.ParaIdx));
            }
            return new ProofingReviewPosition(start.Block, start.Offset);
        }
    }

    private IReadOnlyList<ProofingReviewIssue> CollectProofingReviewIssues()
    {
        return ProofingDiagnosticPlanner.Build(_doc, spellCheckEnabled: true, _customDictionary.Words, EffectiveGrammarOptions, SpellingProvider, includeTables: true)
            .Where(IsActiveProofingDiagnostic)
            .Select(ProofingReviewIssue.FromDiagnostic)
            .ToArray();
    }

    private GrammarCheckOptions EffectiveGrammarOptions => _proofingReviewIgnoredRules.Count == 0
        ? _grammarOptions
        : new GrammarCheckOptions(_grammarOptions.DisabledRuleIds.Concat(_proofingReviewIgnoredRules));

    private bool IsActiveProofingDiagnostic(ProofingDiagnostic diagnostic)
    {
        if (diagnostic.Kind == ProofingDiagnosticKind.Spelling)
            return !_ignoredProofingWords.Contains(diagnostic.NormalizedWord);

        return diagnostic.RuleId is not { } ruleId
            || diagnostic.BlockIndex < 0
            || diagnostic.BlockIndex >= _doc.Blocks.Count
            || !TryResolveProofingParagraph(diagnostic.BlockIndex, diagnostic.TableParagraph, out var paragraph)
            || !_proofingReviewIgnoredOccurrences.Contains((ruleId, paragraph.PlainText, diagnostic.ParagraphOffset));
    }

    private void SelectProofingReviewIssue(ProofingReviewIssue issue)
    {
        if (issue.TableParagraph is { } address)
        {
            PlaceProofingTableSelection(issue.BlockIndex, address, issue.Offset, issue.Length);
            return;
        }
        if (issue.BlockIndex < 0 || issue.BlockIndex >= _doc.Blocks.Count
            || _doc.Blocks[issue.BlockIndex] is not Paragraph paragraph)
            return;

        _nestedCaret = null;
        _cellCaret = null;
        _cellAnchor = null;
        _hfCaret = null;
        var start = Math.Clamp(issue.Offset, 0, paragraph.PlainText.Length);
        _selectionAnchor = new DocPosition(issue.BlockIndex, start);
        _caret = new DocPosition(issue.BlockIndex, Math.Clamp(start + issue.Length, start, paragraph.PlainText.Length));
        InvalidateVisual();
        CaretMoved?.Invoke();
        ScrollToCaretRequested?.Invoke();
    }

    private bool TryResolveProofingParagraph(int block, TableParagraphAddress? address, out Paragraph paragraph)
    {
        paragraph = null!;
        if (block < 0 || block >= _doc.Blocks.Count)
            return false;
        if (address is not null)
        {
            if (!RecursiveTableCellAddress.TryGetCell(_doc, block, address, out _, out var cell, out var index))
                return false;
            paragraph = cell.Paragraphs[index];
            return true;
        }
        if (_doc.Blocks[block] is not Paragraph body)
            return false;
        paragraph = body;
        return true;
    }

    private static TableParagraphAddress NormalizeProofingAddress(TableParagraphAddress address) =>
        address.NestedParagraph is { } child
            ? address with { ParagraphIndex = -1, NestedParagraph = NormalizeProofingAddress(child) }
            : address;

    private void PlaceProofingTableSelection(int block, TableParagraphAddress address, int offset, int length)
    {
        if (!TryResolveProofingParagraph(block, address, out var paragraph))
            return;
        var start = Math.Clamp(offset, 0, paragraph.PlainText.Length);
        var end = Math.Clamp(start + length, start, paragraph.PlainText.Length);
        if (address.NestedTableIndex is not null)
        {
            var stop = _nestedCaretStops.FirstOrDefault(s => s.Block == block && NormalizeProofingAddress(s.Address) == address)
                ?? new NestedCaretStop(block, address, paragraph, end, default, default);
            _nestedCaret = stop with { Offset = end };
            _nestedBlockAnchor = null;
            _nestedAnchor = start;
            _nestedAnchorParagraph = null;
            _cellCaret = null;
            _cellAnchor = null;
            _hfCaret = null;
            _selectionAnchor = _caret = new DocPosition(block, 0);
        }
        else
        {
            var row = ((Table)_doc.Blocks[block]).Rows[address.RowIndex];
            var col = TableGridProjection.StartColumn(row, address.CellIndex);
            if (col < 0)
                return;
            _nestedCaret = null;
            _nestedBlockAnchor = null;
            PlaceFindReplaceSelection(new FindReplaceMatch(block, start, end - start,
                address.RowIndex, col, address.ParagraphIndex));
        }
        InvalidateVisual();
        CaretMoved?.Invoke();
        ScrollToCaretRequested?.Invoke();
    }

    private bool ApplyProofingReviewReplacements(IReadOnlyList<ProofingReviewReplacement> replacements)
    {
        if (replacements.Count == 0 || IsEditingLocked || _bus.IsUndoGroupOpen)
            return false;
        foreach (var replacement in replacements)
        {
            if (!TryResolveProofingParagraph(replacement.BlockIndex, replacement.TableParagraph, out var paragraph)
                || replacement.Offset < 0 || replacement.Length < 0
                || replacement.Offset > paragraph.PlainText.Length - replacement.Length
                || !IsTextReplaceable(paragraph))
                return false;
            if (replacement.TableParagraph is not null && !TrackChangesEnabled
                && !RevisionEditPlanner.CanReplacePlainTextRange(paragraph, replacement.Offset, replacement.Length))
                return false;
        }

        var originalCaret = _caret;
        var originalSelectionAnchor = _selectionAnchor;
        var caret = originalCaret;
        MutationBus.BeginUndoGroup();
        try
        {
            foreach (var replacement in replacements)
            {
                if (replacement.TableParagraph is { } address)
                {
                    if (!TryResolveProofingParagraph(replacement.BlockIndex, address, out var cellParagraph))
                        throw new InvalidOperationException("The proofing paragraph is no longer available.");
                    var format = ActiveFormatting(cellParagraph, replacement.Offset);
                    MutationBus.Execute(new ReplaceTableCellParagraphRunsCommand(replacement.BlockIndex, address, p =>
                    {
                        var clone = DocumentModelCloner.CloneParagraph(p, RevisionClonePolicy.Preserve);
                        p.Runs.Clear();
                        p.Runs.AddRange(clone.Runs);
                        if (TrackChangesEnabled)
                        {
                            var next = RevisionEditPlanner.DeleteRangeAsRevision(p, replacement.Offset,
                                replacement.Offset + replacement.Length, RevisionAuthor,
                                _editingSession.RevisionDateXmlForEdit()).CaretOffset;
                            RevisionEditPlanner.InsertText(p, next, replacement.Text, format,
                                new(RevisionKind.Inserted, RevisionAuthor, _editingSession.RevisionDateXmlForEdit()));
                        }
                        else
                            RevisionEditPlanner.TryReplacePlainTextRange(p, replacement.Offset, replacement.Length, replacement.Text);
                    }));
                    continue;
                }
                var range = new DocumentTextRange(
                    new DocumentTextPosition(replacement.BlockIndex, replacement.Offset),
                    new DocumentTextPosition(replacement.BlockIndex, replacement.Offset + replacement.Length));
                DocumentBodyEditorActionResult result;
                var applied = replacement.Text.Length == 0
                    ? MutationSession.Body.TryApplyDeletion(
                        range,
                        DocumentBodyDeleteDirection.Forward,
                        TrackChangesEnabled,
                        out result)
                    : MutationSession.Body.TryApplyTextInput(
                        range,
                        new DocumentBodyTextInput(
                            replacement.Text,
                            TrackChangesEnabled,
                            ActiveFormatting((Paragraph)_doc.Blocks[replacement.BlockIndex], replacement.Offset)),
                        out result);
                if (!applied)
                {
                    MutationBus.RollbackUndoGroup();
                    _caret = originalCaret;
                    _selectionAnchor = originalSelectionAnchor;
                    return false;
                }

                caret = new DocPosition(result.Caret.BlockIndex, result.Caret.Offset);
            }

            MutationBus.CommitUndoGroup(replacements.Count > 1 ? "Change All" : "Spelling and Grammar");
            if (replacements[^1] is { TableParagraph: { } finalAddress } final)
            {
                PlaceProofingTableSelection(final.BlockIndex, finalAddress, final.Offset, 0);
                PruneOrphanedCommentAndNoteAnchorsIfAny();
                InvalidateLayoutAndVisual();
                return true;
            }
            _nestedCaret = null;
            _cellCaret = null;
            _cellAnchor = null;
            _caret = caret;
            _selectionAnchor = caret;
            PruneOrphanedCommentAndNoteAnchorsIfAny();
            return true;
        }
        catch
        {
            if (_bus.IsUndoGroupOpen)
                MutationBus.RollbackUndoGroup();
            _caret = originalCaret;
            _selectionAnchor = originalSelectionAnchor;
            throw;
        }
    }

    private void IgnoreProofingReviewOnce(ProofingReviewIssue issue)
    {
        if (issue.Kind == ProofingReviewIssueKind.Spelling)
            return;

        if (issue.RuleId is not { } ruleId || issue.BlockIndex < 0 || issue.BlockIndex >= _doc.Blocks.Count
            || !TryResolveProofingParagraph(issue.BlockIndex, issue.TableParagraph, out var paragraph))
            return;
        _proofingReviewIgnoredOccurrences.Add((ruleId, paragraph.PlainText, issue.Offset));
        InvalidateVisual();
    }

    private void IgnoreProofingReviewSpelling(ProofingReviewIssue issue)
    {
        var normalized = ProofingDiagnosticPlanner.NormalizeWord(issue.Text);
        if (normalized is not null)
        {
            _ignoredProofingWords.Add(normalized);
            InvalidateVisual();
        }
    }

    private void IgnoreProofingReviewRule(string ruleId)
    {
        _proofingReviewIgnoredRules.Add(ruleId);
        _proofingReviewIgnoredOccurrences.RemoveWhere(item => item.RuleId == ruleId);
        InvalidateVisual();
    }

    private bool ExecuteGrammarContextMenuCommand(ProofingReviewIssue issue, RibbonCommandId commandId)
    {
        if (ProofingContextMenuPlanner.TryParseReplacement(commandId, out var index))
        {
            if (index < issue.Suggestions.Count)
            {
                var suggestion = issue.Suggestions[index];
                ApplyProofingReviewReplacements([new ProofingReviewReplacement(
                    issue.BlockIndex, suggestion.Offset, suggestion.Length, suggestion.Replacement, issue.TableParagraph)]);
            }
            return true;
        }

        switch (commandId.Value)
        {
            case ProofingContextMenuPlanner.GrammarIgnoreOnce:
                IgnoreProofingReviewOnce(issue);
                return true;
            case ProofingContextMenuPlanner.GrammarIgnoreRule when issue.RuleId is { } ruleId:
                IgnoreProofingReviewRule(ruleId);
                return true;
            default:
                return false;
        }
    }

    private sealed class ProofingReviewHost(DocumentView editor) : IProofingReviewHost
    {
        public ProofingReviewPosition CaretPosition => editor.ProofingReviewCaretPosition;
        public IReadOnlyList<ProofingReviewIssue> CollectIssues() => editor.CollectProofingReviewIssues();
        public void SelectIssue(ProofingReviewIssue issue) => editor.SelectProofingReviewIssue(issue);
        public bool ApplyReplacements(IReadOnlyList<ProofingReviewReplacement> replacements) =>
            editor.ApplyProofingReviewReplacements(replacements);
        public void IgnoreOnce(ProofingReviewIssue issue) => editor.IgnoreProofingReviewOnce(issue);
        public void IgnoreSpelling(ProofingReviewIssue issue) => editor.IgnoreProofingReviewSpelling(issue);
        public void AddToDictionary(ProofingReviewIssue issue) => editor.AddToDictionary(issue.Text);
        public void IgnoreGrammarRule(string ruleId) => editor.IgnoreProofingReviewRule(ruleId);
    }
}
