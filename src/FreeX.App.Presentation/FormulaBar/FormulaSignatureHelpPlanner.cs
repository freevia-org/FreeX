using FreeX.App.Presentation.Dialogs;
using System.Globalization;

namespace FreeX.App.Presentation.FormulaBar;

/// <summary>
/// One argument in a live signature tooltip, with whether it is the argument the caret currently
/// sits inside (rendered bold in Excel's own ScreenTip).
/// </summary>
public readonly record struct FormulaSignatureArgument(string Name, bool Optional, bool IsCurrent);

/// <summary>
/// The resolved signature-help state for the function call enclosing the caret: the function's
/// name and its ordered argument list, with the current argument flagged.
/// </summary>
public sealed record FormulaSignatureHelpInfo(
    string FunctionName,
    IReadOnlyList<FormulaSignatureArgument> Arguments);

/// <summary>
/// Portable, UI-free planner behind Excel's live function-signature ScreenTip: while the caret sits
/// inside an open function call (after typing e.g. <c>=VLOOKUP(</c>), resolves which function call
/// encloses the caret and which argument position the caret is currently in, so a thin shell-side
/// tooltip can render "VLOOKUP(lookup_value, table_array, **col_index_num**, [range_lookup])" with
/// the live argument bolded. Re-bolds as the user types past each comma.
/// </summary>
/// <remarks>
/// Per-function argument names/optionality already live in <see cref="FunctionArgumentCatalog"/>
/// (used by the Insert Function / Function Arguments dialogs); this planner adds only the "which
/// call, which argument" resolution driven by caret position, kept dependency-free of any UI type so
/// it is directly unit-testable and reusable from either shell's formula editor.
/// </remarks>
public static class FormulaSignatureHelpPlanner
{
    /// <summary>
    /// Resolves the signature-help info for the caret position, or null when the caret is not inside
    /// any function call's argument list (e.g. before the first "=" or past the call's closing
    /// parenthesis). Plain grouping inside a function retains the enclosing function signature.
    /// </summary>
    public static FormulaSignatureHelpInfo? Resolve(string? text, int caretIndex, CultureInfo? culture = null)
    {
        if (string.IsNullOrEmpty(text) || !text.StartsWith("=", StringComparison.Ordinal))
            return null;

        var clampedCaret = Math.Clamp(caretIndex, 0, text.Length);
        var separator = (culture ?? CultureInfo.CurrentCulture).TextInfo.ListSeparator;
        if (!TryFindEnclosingCall(text, clampedCaret, separator, out var openParenIndex, out var currentArgumentIndex))
            return null;

        if (!TryReadFunctionName(text, openParenIndex, out var nameStart, out var nameLength))
            return null;

        var functionName = text.Substring(nameStart, nameLength).ToUpperInvariant();
        var specs = FunctionArgumentCatalog.GetArgumentSpecs(functionName);
        if (specs.Count == 0)
            return new FormulaSignatureHelpInfo(functionName, []);

        var highlightedIndex = Math.Min(currentArgumentIndex, specs.Count - 1);
        var arguments = new FormulaSignatureArgument[specs.Count];
        for (var i = 0; i < specs.Count; i++)
            arguments[i] = new FormulaSignatureArgument(specs[i].Name, specs[i].Optional, i == highlightedIndex);

        return new FormulaSignatureHelpInfo(functionName, arguments);
    }

    /// <summary>
    /// Scans to the caret, ignoring separators inside strings, sheet names, arrays and structured
    /// references. Each open parenthesis tracks its own argument index.
    /// </summary>
    private static bool TryFindEnclosingCall(string text, int caretIndex, string separator, out int openParenIndex, out int argumentIndex)
    {
        openParenIndex = -1;
        argumentIndex = 0;
        var frames = new List<(int Open, int Argument, int ArrayDepth)>();
        var arrayDepth = 0;
        var bracketDepth = 0;
        char quote = '\0';
        for (var i = 0; i < caretIndex; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                if (c == quote)
                {
                    if (i + 1 < caretIndex && text[i + 1] == quote)
                        i++;
                    else
                        quote = '\0';
                }
                continue;
            }
            if (bracketDepth > 0)
            {
                if (c == '[') bracketDepth++;
                else if (c == ']') bracketDepth--;
                continue;
            }
            if (c is '"' or '\'')
            {
                quote = c;
                continue;
            }
            if (c == '[') { bracketDepth++; continue; }
            if (c == '{') { arrayDepth++; continue; }
            if (c == '}') { arrayDepth = Math.Max(0, arrayDepth - 1); continue; }
            if (c == '(')
                frames.Add((i, 0, arrayDepth));
            else if (c == ')' && frames.Count > 0)
                frames.RemoveAt(frames.Count - 1);
            else if (frames.Count > 0 && frames[^1].ArrayDepth == arrayDepth &&
                     !string.IsNullOrEmpty(separator) && i + separator.Length <= caretIndex &&
                     text.AsSpan(i, separator.Length).SequenceEqual(separator.AsSpan()))
            {
                var frame = frames[^1];
                frames[^1] = (frame.Open, frame.Argument + 1, frame.ArrayDepth);
                i += separator.Length - 1;
            }
        }
        // A grouping parenthesis can be nested inside a function argument. Keep the
        // enclosing function visible while the caret is in that grouping.
        for (var index = frames.Count - 1; index >= 0; index--)
        {
            var frame = frames[index];
            if (!TryReadFunctionName(text, frame.Open, out _, out _))
                continue;

            (openParenIndex, argumentIndex, _) = frame;
            return true;
        }

        return false;
    }

    private static bool TryReadFunctionName(string text, int openParenIndex, out int nameStart, out int nameLength)
    {
        nameStart = openParenIndex;
        nameLength = 0;

        var i = openParenIndex;
        while (i > 0 && IsFunctionNameChar(text[i - 1]))
            i--;

        if (i == openParenIndex)
            return false;

        nameStart = i;
        nameLength = openParenIndex - i;
        return true;
    }

    private static bool IsFunctionNameChar(char c) =>
        char.IsLetterOrDigit(c) || c is '_' or '.';
}
