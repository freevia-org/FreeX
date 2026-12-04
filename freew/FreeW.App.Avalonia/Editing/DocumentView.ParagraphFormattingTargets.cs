using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private IReadOnlyList<ParagraphFormattingTarget> SelectedParagraphFormattingTargets()
    {
        if (IsEditingLocked || _shapeCaret is not null || SelectedCellRange is not null
            || _selectedInlineObject is not null || _selectedFloating is not null
            || _selectedFloatingGroupChild is not null || _selectedFloatingObjects.Count > 0
            || CurrentFindNestedCueIsActive()) return [];
        try
        {
            var targets = new List<ParagraphFormattingTarget>();
            if (_hfCaret is { } hf)
            {
                // Canonicalize an ordered story's native caret before capturing source ownership.
                ResolveOrderedHfSelectionOwners();
                hf = _hfCaret!.Value;
                if (_hfSelectionAnchor is { } anchor && !SameHfStory(hf.Target, anchor.Target)) return [];
                var selection = NormalizedHfSelection();
                var first = selection?.Start.ParagraphIndex ?? hf.Target.ParaIdx;
                var last = selection?.End.ParagraphIndex ?? first;
                if (first < 0 || last < first) return [];
                for (var index = first; index <= last; index++)
                {
                    var address = ResolveOrderedHfTarget(HfTargetAt(hf.Target, index));
                    if (GetHfParagraph(address) is not { } source) return [];
                    targets.Add(ParagraphFormattingTarget.ForHeaderFooter(_doc, address.SectionIndex,
                        address.UseFinalSectionStore, HeaderFooterDialogPlanner.CommandSlotIndexFor(address.Slot),
                        address.ParaIdx, source));
                }
            }
            else if (_cellCaret is { } cell)
            {
                if (GetCellModel(cell.TableBlock, cell.Row, cell.Col) is not { } owner) return [];
                var first = cell.ParaIdx; var last = cell.ParaIdx;
                if (_cellAnchor is { } anchor)
                {
                    // A cross-cell drag or rectangular selection requires its own multi-cell policy.
                    if (anchor.TableBlock != cell.TableBlock || anchor.Row != cell.Row || anchor.Col != cell.Col) return [];
                    first = Math.Min(first, anchor.ParaIdx); last = Math.Max(last, anchor.ParaIdx);
                }
                if (first < 0 || last >= owner.Paragraphs.Count) return [];
                for (var index = first; index <= last; index++)
                    targets.Add(ParagraphFormattingTarget.ForCell(_doc, cell.TableBlock, cell.Row, cell.Col,
                        index, owner.Paragraphs[index]));
            }
            else
            {
                var selection = NormalizedSelection();
                var first = selection?.Start.Block ?? _caret.Block;
                var last = selection?.End.Block ?? _caret.Block;
                if (first < 0 || last < first || last >= _doc.Blocks.Count) return [];
                for (var index = first; index <= last; index++)
                    if (_doc.Blocks[index] is Paragraph source)
                        targets.Add(ParagraphFormattingTarget.ForBody(_doc, index, source));
            }
            return targets.Any(target => !IsParagraphFormattingEligible(target.Paragraph) || !target.CanFormat) ? [] : targets;
        }
        catch (InvalidOperationException)
        {
            // Availability and a delayed modal refuse stale/opaque story owners without repairing them.
            // Executed history commands still report an ownership violation rather than retargeting.
            return [];
        }
    }
}
