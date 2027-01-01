using System.Text;
using NPOI.SS.Formula.PTG;

namespace FreeX.Core.IO;

/// <summary>
/// NPOI's parser reads the intersection operator (a space: B1:B2 B1:B3) at the top of a formula
/// and inside parentheses, but not as a function's argument: =SUM(B1:B2 B1:B3) fails to parse,
/// and the save kept only its value. Such an argument is put in parentheses for the parser, and
/// the parentheses it added are taken out of the tokens again, so the formula is stored as Excel
/// stores it.
/// </summary>
internal static class ExcelIntersectionArguments
{
    /// <summary>
    /// The formula with each function argument that holds an intersection in parentheses.
    /// <paramref name="added"/> gives, for each parenthesis added, its place among the formula's
    /// grouping parentheses, in the order they close, which is the order of NPOI's parenthesis tokens.
    /// </summary>
    public static string Wrap(string formula, out IReadOnlyList<int> added)
    {
        added = [];
        if (!formula.Contains(' ', StringComparison.Ordinal))
            return formula;

        // The spans of the arguments to wrap, as (start, end) with end the index of the ',' or ')'.
        var spans = new List<(int Start, int End)>();
        var frames = new Stack<(bool IsCall, int ArgumentStart, bool HasIntersection)>();
        for (var index = 0; index < formula.Length; index++)
        {
            var ch = formula[index];
            if (ch is '"' or '\'')
            {
                index = SkipQuoted(formula, index);
                continue;
            }

            if (ch == '[')
            {
                var close = formula.IndexOf(']', index);
                if (close < 0)
                    return formula;
                index = close;
                continue;
            }

            if (ch == '{')
            {
                var close = formula.IndexOf('}', index);
                if (close < 0)
                    return formula;
                index = close;
                continue;
            }

            switch (ch)
            {
                case '(':
                    frames.Push((IsCallParenthesis(formula, index), index + 1, false));
                    break;
                case ',' when frames.Count > 0:
                {
                    var frame = frames.Pop();
                    if (frame.IsCall && frame.HasIntersection)
                        spans.Add((frame.ArgumentStart, index));
                    frames.Push((frame.IsCall, index + 1, false));
                    break;
                }
                case ')' when frames.Count > 0:
                {
                    var frame = frames.Pop();
                    if (frame.IsCall && frame.HasIntersection)
                        spans.Add((frame.ArgumentStart, index));
                    break;
                }
                case ' ' when frames.Count > 0 && frames.Peek().IsCall && IsIntersection(formula, index):
                {
                    var frame = frames.Pop();
                    frames.Push((frame.IsCall, frame.ArgumentStart, true));
                    break;
                }
            }
        }

        if (spans.Count == 0 || frames.Count != 0)
            return formula;

        var opens = new HashSet<int>(spans.Select(span => span.Start));
        var closes = new HashSet<int>(spans.Select(span => span.End));
        var text = new StringBuilder(formula.Length + spans.Count * 2);
        var ours = new HashSet<int>();
        for (var index = 0; index <= formula.Length; index++)
        {
            if (closes.Contains(index))
            {
                ours.Add(text.Length);
                text.Append(')');
            }

            if (opens.Contains(index))
                text.Append('(');
            if (index < formula.Length)
                text.Append(formula[index]);
        }

        var wrapped = text.ToString();
        added = GroupingClosings(wrapped, ours);
        return wrapped;
    }

    /// <summary>The tokens without the parentheses <see cref="Wrap"/> added, with IF's jumps moved to match.</summary>
    public static Ptg[] Strip(Ptg[] tokens, IReadOnlyList<int> added)
    {
        if (added.Count == 0)
            return tokens;

        // CHOOSE's jump table is left as NPOI wrote it, parentheses and all.
        if (tokens.Any(token => token is AttrPtg { IsOptimizedChoose: true }))
            return tokens;

        var remove = new HashSet<int>(added);
        var removed = new bool[tokens.Length];
        var parenthesis = 0;
        for (var index = 0; index < tokens.Length; index++)
        {
            if (tokens[index] is ParenthesisPtg)
                removed[index] = remove.Contains(parenthesis++);
        }

        // Where each token starts, before and after.
        var before = new int[tokens.Length + 1];
        var after = new int[tokens.Length + 1];
        for (var index = 0; index < tokens.Length; index++)
        {
            before[index + 1] = before[index] + tokens[index].Size;
            after[index + 1] = after[index] + (removed[index] ? 0 : tokens[index].Size);
        }

        for (var index = 0; index < tokens.Length; index++)
        {
            if (tokens[index] is not AttrPtg attr || !(attr.IsOptimizedIf || attr.IsSkip))
                continue;
            // A skip jumps one byte further than it says.
            var extra = attr.IsSkip ? 1 : 0;
            var target = Array.IndexOf(before, before[index + 1] + attr.Data + extra, index + 1);
            if (target < 0)
                return tokens; // not at a token: the parentheses are kept
            attr.Data = (short)(after[target] - after[index + 1] - extra);
        }

        return tokens.Where((_, index) => !removed[index]).ToArray();
    }

    /// <summary>
    /// Makes the references the range, union and intersection operators take reference class, as
    /// Excel writes them. NPOI gives them value class, and Excel then takes one cell of each: it
    /// showed #VALUE! for =SUM(B1:B2 B1:B3). True when a class changed.
    /// </summary>
    public static bool UseReferenceOperands(Ptg[] tokens)
    {
        if (!tokens.Any(token => token is IntersectionPtg or UnionPtg or RangePtg))
            return false;

        // The token each operand on the stack stands for, or -1 for one made by an operator or call.
        var stack = new Stack<int>();
        var operands = new List<int>();
        for (var index = 0; index < tokens.Length; index++)
        {
            switch (tokens[index])
            {
                case MemAreaPtg or MemErrPtg or MemFuncPtg or ParenthesisPtg:
                    break;
                case AttrPtg { IsSum: true }:
                    if (stack.Count == 0)
                        return false;
                    stack.Pop();
                    stack.Push(-1);
                    break;
                case AttrPtg:
                    break;
                case OperationPtg operation:
                    if (stack.Count < operation.NumberOfOperands)
                        return false;
                    for (var operand = 0; operand < operation.NumberOfOperands; operand++)
                    {
                        var popped = stack.Pop();
                        if (operation is IntersectionPtg or UnionPtg or RangePtg && popped >= 0)
                            operands.Add(popped);
                    }

                    stack.Push(-1);
                    break;
                case RefPtgBase or AreaPtgBase or Ref3DPtg or Area3DPtg or NamePtg or NameXPtg:
                    stack.Push(index);
                    break;
                case OperandPtg or ScalarConstantPtg or ArrayPtg:
                    stack.Push(-1);
                    break;
                default:
                    return false;
            }
        }

        // The token that marks the whole formula's reference expression (=B1:B3 B2) takes the
        // formula's value class, as Excel writes it; inside a call it stays a reference.
        var changed = false;
        if (tokens[0] is MemAreaPtg or MemFuncPtg && tokens[^1] is IntersectionPtg or UnionPtg or RangePtg &&
            tokens[0].PtgClass != Ptg.CLASS_VALUE)
        {
            tokens[0].PtgClass = Ptg.CLASS_VALUE;
            changed = true;
        }

        foreach (var operand in operands)
        {
            if (tokens[operand].IsBaseToken || tokens[operand].PtgClass == Ptg.CLASS_REF)
                continue;
            tokens[operand].PtgClass = Ptg.CLASS_REF;
            changed = true;
        }

        return changed;
    }

    // A space between two operands (B1:B2 B1:B3, Rng $A:$A, A1 (B1:C2)) is the intersection
    // operator; one next to an operator, a comma or a parenthesis is not.
    private static bool IsIntersection(string formula, int index)
    {
        var previous = index - 1;
        while (previous >= 0 && formula[previous] == ' ')
            previous--;
        var next = index + 1;
        while (next < formula.Length && formula[next] == ' ')
            next++;
        if (previous < 0 || next >= formula.Length || formula[index - 1] == ' ')
            return false;

        var left = formula[previous];
        var right = formula[next];
        return (char.IsLetterOrDigit(left) || left is '$' or '_' or ')' or '\'' or ']' or '.') &&
               (char.IsLetterOrDigit(right) || right is '$' or '_' or '(' or '\'' or '[');
    }

    // A parenthesis right after a name opens a call's arguments; any other groups.
    private static bool IsCallParenthesis(string formula, int index) =>
        index > 0 && (char.IsLetterOrDigit(formula[index - 1]) || formula[index - 1] is '_' or '.');

    private static int SkipQuoted(string formula, int start)
    {
        var quote = formula[start];
        for (var index = start + 1; index < formula.Length; index++)
        {
            if (formula[index] != quote)
                continue;
            if (index + 1 < formula.Length && formula[index + 1] == quote)
            {
                index++;
                continue;
            }

            return index;
        }

        return formula.Length;
    }

    // The places, among the grouping parentheses in the order they close, of the closings at the
    // given positions.
    private static List<int> GroupingClosings(string formula, HashSet<int> positions)
    {
        var result = new List<int>();
        var calls = new Stack<bool>();
        var grouping = 0;
        for (var index = 0; index < formula.Length; index++)
        {
            var ch = formula[index];
            if (ch is '"' or '\'')
            {
                index = SkipQuoted(formula, index);
                continue;
            }

            if (ch is '[' or '{')
            {
                index = formula.IndexOf(ch == '[' ? ']' : '}', index);
                continue;
            }

            if (ch == '(')
            {
                calls.Push(IsCallParenthesis(formula, index));
            }
            else if (ch == ')' && calls.Count > 0 && !calls.Pop())
            {
                if (positions.Contains(index))
                    result.Add(grouping);
                grouping++;
            }
        }

        return result;
    }
}
