using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.FormulaBar;

public sealed record ExcelTextEdit(string Text, int SelectionStart, int SelectionLength);

public static class ExcelTextEditorPlanner
{
    // Excel stores an in-cell Alt+Enter line break as LF (U+000A), independent of the host OS.
    public const string CellLineBreak = "\n";

    public static ExcelTextEdit InsertLineBreak(
        string text,
        int selectionStart,
        int selectionLength)
    {
        var safeStart = Math.Clamp(selectionStart, 0, text.Length);
        var safeLength = Math.Clamp(selectionLength, 0, text.Length - safeStart);
        var updated = text.Remove(safeStart, safeLength).Insert(safeStart, CellLineBreak);
        return new ExcelTextEdit(updated, safeStart + CellLineBreak.Length, 0);
    }

    public static bool TryCycleFormulaReference(string text, int caretIndex, out ExcelTextEdit edit)
        => TryCycleFormulaReference(text, caretIndex, anchor: null, useR1C1ReferenceStyle: false, out edit);

    public static bool TryCycleFormulaReference(
        string text,
        int caretIndex,
        CellAddress? anchor,
        bool useR1C1ReferenceStyle,
        out ExcelTextEdit edit)
    {
        var safeCaretIndex = Math.Clamp(caretIndex, 0, text.Length);
        edit = new ExcelTextEdit(text, safeCaretIndex, 0);
        if (!text.StartsWith("=", StringComparison.Ordinal))
            return false;

        var cycled = string.Empty;
        var selectionStart = 0;
        var selectionLength = 0;
        var changed = useR1C1ReferenceStyle && anchor is { } address
            ? FormulaReferenceCycler.TryCycleR1C1ReferenceAtCaret(
                text,
                safeCaretIndex,
                address,
                out cycled,
                out selectionStart,
                out selectionLength)
            : FormulaReferenceCycler.TryCycleReferenceAtCaret(
                text,
                safeCaretIndex,
                out cycled,
                out selectionStart,
                out selectionLength);

        if (!changed)
            return false;

        edit = new ExcelTextEdit(cycled, selectionStart, selectionLength);
        return true;
    }
}
