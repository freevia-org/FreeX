using Free.Shared.Ribbon;
using FreeW.App.Presentation.Proofing;
using FreeW.App.Presentation.Editing;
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
            return new ProofingReviewPosition(start.Block, start.Offset);
        }
    }

    private IReadOnlyList<ProofingReviewIssue> CollectProofingReviewIssues()
    {
        return ProofingDiagnosticPlanner.Build(_doc, spellCheckEnabled: true, _customDictionary.Words, EffectiveGrammarOptions, SpellingProvider)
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
            || _doc.Blocks[diagnostic.BlockIndex] is not Paragraph paragraph
            || !_proofingReviewIgnoredOccurrences.Contains((ruleId, paragraph.PlainText, diagnostic.ParagraphOffset));
    }

    private void SelectProofingReviewIssue(ProofingReviewIssue issue)
    {
        if (issue.BlockIndex < 0 || issue.BlockIndex >= _doc.Blocks.Count
            || _doc.Blocks[issue.BlockIndex] is not Paragraph paragraph)
            return;

        var start = Math.Clamp(issue.Offset, 0, paragraph.PlainText.Length);
        _selectionAnchor = new DocPosition(issue.BlockIndex, start);
        _caret = new DocPosition(issue.BlockIndex, Math.Clamp(start + issue.Length, start, paragraph.PlainText.Length));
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
            if (replacement.BlockIndex < 0 || replacement.BlockIndex >= _doc.Blocks.Count
                || _doc.Blocks[replacement.BlockIndex] is not Paragraph paragraph
                || replacement.Offset < 0 || replacement.Length < 0
                || replacement.Offset + replacement.Length > paragraph.PlainText.Length)
                return false;
        }

        var originalCaret = _caret;
        var originalSelectionAnchor = _selectionAnchor;
        var caret = originalCaret;
        _bus.BeginUndoGroup();
        try
        {
            foreach (var replacement in replacements)
            {
                var range = new DocumentTextRange(
                    new DocumentTextPosition(replacement.BlockIndex, replacement.Offset),
                    new DocumentTextPosition(replacement.BlockIndex, replacement.Offset + replacement.Length));
                DocumentBodyEditorActionResult result;
                var applied = replacement.Text.Length == 0
                    ? _editingSession.Body.TryApplyDeletion(
                        range,
                        DocumentBodyDeleteDirection.Forward,
                        TrackChangesEnabled,
                        out result)
                    : _editingSession.Body.TryApplyTextInput(
                        range,
                        new DocumentBodyTextInput(
                            replacement.Text,
                            TrackChangesEnabled,
                            ActiveFormatting((Paragraph)_doc.Blocks[replacement.BlockIndex], replacement.Offset)),
                        out result);
                if (!applied)
                {
                    _bus.RollbackUndoGroup();
                    _caret = originalCaret;
                    _selectionAnchor = originalSelectionAnchor;
                    return false;
                }

                caret = new DocPosition(result.Caret.BlockIndex, result.Caret.Offset);
            }

            _bus.CommitUndoGroup(replacements.Count > 1 ? "Change All" : "Spelling and Grammar");
            _caret = caret;
            _selectionAnchor = caret;
            PruneOrphanedCommentAndNoteAnchorsIfAny();
            return true;
        }
        catch
        {
            if (_bus.IsUndoGroupOpen)
                _bus.RollbackUndoGroup();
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
            || _doc.Blocks[issue.BlockIndex] is not Paragraph paragraph)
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
                    issue.BlockIndex, suggestion.Offset, suggestion.Length, suggestion.Replacement)]);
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
