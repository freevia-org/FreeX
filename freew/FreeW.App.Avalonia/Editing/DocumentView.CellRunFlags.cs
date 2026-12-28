using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private bool ToggleCellRunFlag(Func<RunFormatting, bool> get, Func<RunFormatting, bool, RunFormatting> set)
    {
        if (_cellCaret is not { } caret) return false;
        if (IsEditingLocked || caret.TableBlock < 0 || caret.TableBlock >= _doc.Blocks.Count
            || _doc.Blocks[caret.TableBlock] is not Table table) return true;
        var paragraph = GetCellParagraph(caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx);
        if (paragraph is null || !IsEditableCellParagraph(paragraph)) return true;

        if (_cellAnchor is not { } anchor || CompareCellEndpoints(anchor, caret) == 0)
        {
            var format = _pendingRunFmt ?? ActiveFormatting(paragraph, caret.Offset);
            _pendingRunFmt = set(format, !get(format));
            return true;
        }
        if (anchor.TableBlock != caret.TableBlock) return true;
        var (start, end) = CompareCellEndpoints(anchor, caret) <= 0 ? (anchor, caret) : (caret, anchor);
        var first = CanonicalCellEntry(table, caret.TableBlock, start.Row, start.Col);
        var last = CanonicalCellEntry(table, caret.TableBlock, end.Row, end.Col);
        if (first is null || last is null) return true;
        var cells = EnumerateLogicalCells(table, caret.TableBlock).ToList();
        var firstIndex = cells.FindIndex(c => ReferenceEquals(c.Cell, first.Value.Cell));
        var lastIndex = cells.FindIndex(c => ReferenceEquals(c.Cell, last.Value.Cell));
        if (firstIndex < 0 || lastIndex < firstIndex) return true;
        var allSet = true;
        var sawText = false;
        for (var i = firstIndex; i <= lastIndex; i++)
        {
            var cell = cells[i].Cell;
            for (var j = 0; j < cell.Paragraphs.Count; j++)
            {
                if ((i == firstIndex && j < start.ParaIdx) || (i == lastIndex && j > end.ParaIdx)) continue;
                var p = cell.Paragraphs[j];
                if (!IsEditableCellParagraph(p)) return true;
                var lo = i == firstIndex && j == start.ParaIdx ? start.Offset : 0;
                var hi = i == lastIndex && j == end.ParaIdx ? end.Offset : p.PlainText.Length;
                var offset = 0;
                foreach (var run in p.Runs)
                {
                    var next = offset + run.Text.Length;
                    if (Math.Min(hi, next) > Math.Max(lo, offset))
                    {
                        sawText = true;
                        allSet &= get(run.Formatting);
                    }
                    offset = next;
                }
            }
        }
        if (sawText) ApplyCharacterDecoration(f => set(f, !allSet));
        return true;
    }
}
