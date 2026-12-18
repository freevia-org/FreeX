using System.Globalization;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public sealed record FormulaEvaluationSummary(
    SheetId SheetId,
    string SheetName,
    CellAddress Address,
    string FormulaText,
    string ValueText,
    IReadOnlyList<FormulaEvaluationStep> Steps);

public sealed record FormulaEvaluationStep(
    string Expression,
    string ValueText,
    FormulaEvaluationSummary? NestedSummary = null)
{
    // Includes occurrences in skipped branches, which are absent from the step list.
    public int? ExpressionOccurrence { get; init; }
    internal int? ParentStepIndex { get; init; }
}

public sealed record FormulaEvaluationHighlight(string Prefix, string Highlight, string Suffix);

public sealed class FormulaEvaluationSession
{
    private readonly Stack<FormulaEvaluationSessionFrame> _parentFrames = [];
    private readonly FormulaEvaluationSummary _initialSummary;
    private FormulaEvaluationSummary _summary;

    private FormulaEvaluationSession(FormulaEvaluationSummary summary)
    {
        _initialSummary = summary;
        _summary = summary;
    }

    /// <summary>Returns to the first step of the original formula, including after stepping into references.</summary>
    public void Restart()
    {
        _parentFrames.Clear();
        _summary = _initialSummary;
        CurrentStepIndex = 0;
    }

    public FormulaEvaluationSummary Summary => _summary;
    public int CurrentStepIndex { get; private set; }
    public int CurrentStepNumber => CurrentStepIndex + 1;
    public int StepCount => Summary.Steps.Count;
    public bool CanMovePrevious => CurrentStepIndex > 0;
    public bool CanMoveNext => CurrentStepIndex < Summary.Steps.Count - 1;
    public bool CanStepIn => CurrentStep?.NestedSummary is not null;
    public bool CanStepOut => _parentFrames.Count > 0 || FindContainingStepIndex() is not null;
    public FormulaEvaluationStep? CurrentStep =>
        Summary.Steps.Count == 0 ? null : Summary.Steps[CurrentStepIndex];
    public FormulaEvaluationHighlight CurrentHighlight => BuildCurrentHighlight();

    public static FormulaEvaluationSession Start(FormulaEvaluationSummary summary) => new(summary);

    public bool MoveNext()
    {
        if (!CanMoveNext)
            return false;

        CurrentStepIndex++;
        return true;
    }

    public bool MovePrevious()
    {
        if (!CanMovePrevious)
            return false;

        CurrentStepIndex--;
        return true;
    }

    public bool StepIn()
    {
        if (CurrentStep?.NestedSummary is not { } nestedSummary)
            return false;

        _parentFrames.Push(new FormulaEvaluationSessionFrame(_summary, CurrentStepIndex));
        _summary = nestedSummary;
        CurrentStepIndex = 0;
        return true;
    }

    public bool StepOut()
    {
        if (_parentFrames.TryPop(out var parent))
        {
            _summary = parent.Summary;
            CurrentStepIndex = parent.StepIndex;
            return true;
        }

        if (FindContainingStepIndex() is { } containingStepIndex)
        {
            CurrentStepIndex = containingStepIndex;
            return true;
        }

        return false;
    }

    private int? FindContainingStepIndex()
    {
        if (CurrentStep?.ParentStepIndex is { } parentIndex)
            return parentIndex >= 0 ? parentIndex : null;

        var expression = CurrentStep?.Expression;
        if (string.IsNullOrWhiteSpace(expression))
            return null;

        for (var index = CurrentStepIndex + 1; index < Summary.Steps.Count; index++)
        {
            var candidate = Summary.Steps[index].Expression;
            if (candidate.Length > expression.Length &&
                candidate.Contains(expression, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return null;
    }

    private FormulaEvaluationHighlight BuildCurrentHighlight()
    {
        var formula = Summary.FormulaText;
        var expression = CurrentStep?.Expression;
        if (string.IsNullOrEmpty(expression))
            return new FormulaEvaluationHighlight("", formula, "");

        var occurrence = CurrentStep?.ExpressionOccurrence ?? CountPriorOccurrences(expression) + 1;
        var match = FindExpressionTokenSpan(formula, expression, occurrence);
        if (match is not { } span)
            return new FormulaEvaluationHighlight("", formula, "");

        return new FormulaEvaluationHighlight(
            formula[..span.Start],
            formula.Substring(span.Start, span.Length),
            formula[(span.Start + span.Length)..]);
    }

    /// <summary>
    /// Counts how many steps before <see cref="CurrentStepIndex"/> share the current step's
    /// serialized expression text. CollectSteps walks the AST left-to-right in the same order the
    /// corresponding sub-expressions appear in the source formula, so the Nth step carrying a given
    /// expression text lines up with the Nth textual occurrence of that text in the formula. This
    /// lets a repeated identical sub-expression (e.g. "=A1+A1") highlight the occurrence the current
    /// step actually evaluates instead of always the first one.
    /// </summary>
    private int CountPriorOccurrences(string expression)
    {
        var count = 0;
        for (var i = 0; i < CurrentStepIndex; i++)
        {
            if (string.Equals(Summary.Steps[i].Expression, expression, StringComparison.Ordinal))
                count++;
        }

        return count;
    }

    /// <summary>
    /// Finds the <paramref name="occurrence"/>-th (1-based) match of <paramref name="expression"/>
    /// inside <paramref name="formula"/>, skipping matches that are merely a substring of a longer
    /// reference/identifier token (e.g. "A1" inside "A11") so a repeated identical sub-expression or
    /// a prefix collision highlights the correct span rather than an embedded occurrence.
    /// </summary>
    private static (int Start, int Length)? FindExpressionTokenSpan(string formula, string expression, int occurrence)
    {
        // The serializer omits optional whitespace. Keep a map back to the original
        // text so the highlight includes the user's formatting and quoted spaces.
        var (source, positions) = NormalizeHighlightText(formula);
        var (target, _) = NormalizeHighlightText(expression);
        if (target.Length == 0)
            return null;

        var searchStart = 0;
        var remaining = occurrence;
        while (searchStart <= source.Length - target.Length)
        {
            var index = source.IndexOf(target, searchStart, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
                return null;

            var start = positions[index];
            var end = positions[index + target.Length - 1] + 1;
            var boundaryBefore = start == 0 || !IsFormulaHighlightTokenChar(target[0]) ||
                !IsFormulaHighlightTokenChar(formula[start - 1]);
            var boundaryAfter = end == formula.Length || !IsFormulaHighlightTokenChar(target[^1]) ||
                !IsFormulaHighlightTokenChar(formula[end]);
            if (boundaryBefore && boundaryAfter && --remaining == 0)
                return (start, end - start);

            searchStart = index + 1;
        }
        return null;
    }

    private static (string Text, List<int> Positions) NormalizeHighlightText(string text)
    {
        var characters = new System.Text.StringBuilder(text.Length);
        var positions = new List<int>(text.Length);
        char quote = '\0';
        for (var index = 0; index < text.Length; index++)
        {
            var ch = text[index];
            if (quote == '\0' && char.IsWhiteSpace(ch))
                continue;

            characters.Append(ch);
            positions.Add(index);
            if (quote == '\0')
            {
                if (ch is '\'' or '"')
                    quote = ch;
            }
            else if (ch == quote)
            {
                if (index + 1 < text.Length && text[index + 1] == quote)
                {
                    index++;
                    characters.Append(text[index]);
                    positions.Add(index);
                }
                else
                    quote = '\0';
            }
        }
        return (characters.ToString(), positions);
    }

    private static bool IsFormulaHighlightTokenChar(char value) =>
        char.IsLetterOrDigit(value) || value is '_' or '.' or '$';
}

internal sealed record FormulaEvaluationSessionFrame(FormulaEvaluationSummary Summary, int StepIndex);

public static class FormulaEvaluationSummaryService
{
    public static FormulaEvaluationSummary? GetSummary(Workbook workbook, CellAddress address)
    {
        var sheet = workbook.GetSheet(address.Sheet);
        var cell = sheet?.GetCell(address);
        if (sheet is null || cell?.HasFormula != true || string.IsNullOrWhiteSpace(cell.FormulaText))
            return null;

        return BuildSummary(workbook, sheet, address, cell, []);
    }

    private static FormulaEvaluationSummary BuildSummary(
        Workbook workbook,
        Sheet sheet,
        CellAddress address,
        Cell cell,
        HashSet<CellAddress> visited)
    {
        visited.Add(address);

        return new FormulaEvaluationSummary(
            sheet.Id,
            sheet.Name,
            address,
            "=" + cell.FormulaText,
            FormatValue(cell.Value),
            BuildSteps(workbook, sheet, address, cell.FormulaText!, visited));
    }

    private static IReadOnlyList<FormulaEvaluationStep> BuildSteps(
        Workbook workbook,
        Sheet sheet,
        CellAddress currentCell,
        string formulaText,
        HashSet<CellAddress> visited)
    {
        try
        {
            var ast = new Parser(new Lexer("=" + formulaText).Tokenize()).Parse();
            var evaluator = new FormulaEvaluator();
            var steps = new List<FormulaEvaluationStep>();
            var occurrences = GetExpressionOccurrences(ast);
            var stepIndexes = new Dictionary<FormulaNode, int>(ReferenceEqualityComparer.Instance);
            CollectSteps(ast, sheet, workbook, currentCell, evaluator, steps, visited, occurrences, stepIndexes);
            return steps;
        }
        catch
        {
            return [];
        }
    }

    private static void CollectSteps(
        FormulaNode node,
        Sheet sheet,
        Workbook workbook,
        CellAddress currentCell,
        FormulaEvaluator evaluator,
        List<FormulaEvaluationStep> steps,
        HashSet<CellAddress> visited,
        IReadOnlyDictionary<FormulaNode, int> occurrences,
        Dictionary<FormulaNode, int> stepIndexes)
    {
        switch (node)
        {
            case BinaryOpNode binary:
                CollectSteps(binary.Left, sheet, workbook, currentCell, evaluator, steps, visited, occurrences, stepIndexes);
                CollectSteps(binary.Right, sheet, workbook, currentCell, evaluator, steps, visited, occurrences, stepIndexes);
                break;
            case UnaryOpNode unary:
                CollectSteps(unary.Operand, sheet, workbook, currentCell, evaluator, steps, visited, occurrences, stepIndexes);
                break;
            case FunctionCallNode function:
                if (!CollectConditionalArguments(function, sheet, workbook, currentCell, evaluator, steps, visited, occurrences, stepIndexes))
                    foreach (var arg in function.Arguments)
                        CollectSteps(arg, sheet, workbook, currentCell, evaluator, steps, visited, occurrences, stepIndexes);
                break;
        }

        steps.Add(new FormulaEvaluationStep(
            FormulaSerializer.Serialize(node),
            FormatValue(evaluator.Evaluate(node, sheet, workbook, currentCell)),
            TryBuildNestedSummary(workbook, sheet, node, visited))
        {
            ExpressionOccurrence = occurrences[node],
            ParentStepIndex = -1
        });

        var parentIndex = steps.Count - 1;
        stepIndexes[node] = parentIndex;
        IEnumerable<FormulaNode> children = node switch
        {
            BinaryOpNode binary => [binary.Left, binary.Right],
            UnaryOpNode unary => [unary.Operand],
            FunctionCallNode function => function.Arguments,
            _ => []
        };
        foreach (var child in children)
            if (stepIndexes.TryGetValue(child, out var childIndex))
                steps[childIndex] = steps[childIndex] with { ParentStepIndex = parentIndex };
    }

    private static IReadOnlyDictionary<FormulaNode, int> GetExpressionOccurrences(FormulaNode root)
    {
        var occurrences = new Dictionary<FormulaNode, int>(ReferenceEqualityComparer.Instance);
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void Visit(FormulaNode node)
        {
            switch (node)
            {
                case BinaryOpNode binary:
                    Visit(binary.Left);
                    Visit(binary.Right);
                    break;
                case UnaryOpNode unary:
                    Visit(unary.Operand);
                    break;
                case FunctionCallNode function:
                    foreach (var argument in function.Arguments)
                        Visit(argument);
                    break;
            }
            var expression = FormulaSerializer.Serialize(node);
            counts.TryGetValue(expression, out var count);
            occurrences[node] = counts[expression] = count + 1;
        }
        Visit(root);
        return occurrences;
    }

    // Scalar control flow evaluates only the selected branch. Array conditions can select
    // different branches per element, so retain the full argument walk for those cases.
    private static bool CollectConditionalArguments(
        FunctionCallNode function, Sheet sheet, Workbook workbook, CellAddress currentCell, FormulaEvaluator evaluator,
        List<FormulaEvaluationStep> steps, HashSet<CellAddress> visited,
        IReadOnlyDictionary<FormulaNode, int> occurrences, Dictionary<FormulaNode, int> stepIndexes)
    {
        var args = function.Arguments;
        void Collect(int index) => CollectSteps(args[index], sheet, workbook, currentCell, evaluator, steps, visited, occurrences, stepIndexes);
        ScalarValue Evaluate(int index) => evaluator.Evaluate(args[index], sheet, workbook, currentCell);

        if (function.FunctionName == "IF" && args.Count is 2 or 3)
        {
            // A volatile expression can change between the step preview and the final
            // evaluation. Keep both branches visible when the choice cannot be stable.
            if (ContainsVolatileFunction(args[0]))
                return false;
            var condition = Evaluate(0);
            if (condition is RangeValue)
                return false;
            Collect(0);
            if (condition is not ErrorValue && FormulaEvaluator.TryCoerceCondition(condition) is { } taken)
            {
                if (taken)
                    Collect(1);
                else if (args.Count == 3)
                    Collect(2);
            }
            return true;
        }

        if (function.FunctionName is "IFERROR" or "IFNA" && args.Count == 2)
        {
            if (ContainsVolatileFunction(args[0]))
                return false;
            var value = Evaluate(0);
            if (value is RangeValue)
                return false;
            Collect(0);
            if (value is ErrorValue error &&
                (function.FunctionName == "IFERROR" || error.Code == ErrorValue.NA.Code))
                Collect(1);
            return true;
        }

        if (function.FunctionName == "CHOOSE" && args.Count >= 2)
        {
            if (ContainsVolatileFunction(args[0]))
                return false;
            var indexValue = Evaluate(0);
            if (indexValue is RangeValue)
                return false;
            Collect(0);
            if (FormulaEvaluator.CoerceChooseIndex(indexValue, args.Count) is { } selected)
                Collect(selected);
            return true;
        }

        if (function.FunctionName == "SWITCH" && args.Count >= 3)
        {
            if (ContainsVolatileFunction(args[0]))
                return false;
            var expression = Evaluate(0);
            if (expression is RangeValue)
                return false;
            Collect(0);
            if (expression is ErrorValue)
                return true;

            var pairCount = (args.Count - 1) / 2;
            for (var pair = 0; pair < pairCount; pair++)
            {
                var index = 1 + pair * 2;
                if (ContainsVolatileFunction(args[index]))
                {
                    for (var remaining = index; remaining < args.Count; remaining++)
                        Collect(remaining);
                    return true;
                }
                var value = Evaluate(index);
                if (value is RangeValue)
                {
                    for (var remaining = index; remaining < args.Count; remaining++)
                        Collect(remaining);
                    return true;
                }
                Collect(index);
                if (value is ErrorValue)
                    return true;
                if (BuiltInFunctions.ScalarEquals(expression, value))
                {
                    Collect(index + 1);
                    return true;
                }
            }

            if ((args.Count - 1) % 2 == 1)
                Collect(args.Count - 1);
            return true;
        }

        if (function.FunctionName == "IFS" && args.Count >= 2 && args.Count % 2 == 0)
        {
            for (var index = 0; index < args.Count; index += 2)
            {
                if (ContainsVolatileFunction(args[index]))
                {
                    for (var remaining = index; remaining < args.Count; remaining++)
                        Collect(remaining);
                    return true;
                }
                var condition = Evaluate(index);
                if (condition is RangeValue)
                {
                    for (var remaining = index; remaining < args.Count; remaining++)
                        Collect(remaining);
                    return true;
                }
                Collect(index);
                if (condition is ErrorValue || FormulaEvaluator.TryCoerceCondition(condition) is null)
                    return true;
                if (FormulaEvaluator.TryCoerceCondition(condition) == true)
                {
                    Collect(index + 1);
                    return true;
                }
            }
            return true;
        }

        return false;
    }

    private static bool ContainsVolatileFunction(FormulaNode node) => node switch
    {
        FunctionCallNode function => BuiltInFunctions.IsVolatile(function) ||
            function.Arguments.Any(ContainsVolatileFunction),
        BinaryOpNode binary => ContainsVolatileFunction(binary.Left) || ContainsVolatileFunction(binary.Right),
        UnaryOpNode unary => ContainsVolatileFunction(unary.Operand),
        ArrayConstantNode array => array.Rows.Any(row => row.Any(ContainsVolatileFunction)),
        _ => false
    };

    private static FormulaEvaluationSummary? TryBuildNestedSummary(
        Workbook workbook,
        Sheet sheet,
        FormulaNode node,
        HashSet<CellAddress> visited)
    {
        if (node is not CellRefNode cellRef)
            return null;

        // A precedent reference carrying an explicit SheetName is a cross-sheet reference
        // (see FormulaEvaluator.References.cs) -- resolve it to its own sheet so Step In
        // works for cross-sheet precedents the same way Excel allows, not just same-sheet ones.
        var targetSheet = cellRef.SheetName is null ? sheet : workbook.GetSheet(cellRef.SheetName);
        if (targetSheet is null)
            return null;

        var address = new CellAddress(targetSheet.Id, cellRef.Row, cellRef.ColumnNumber);
        if (!visited.Add(address))
            return null;

        try
        {
            var cell = targetSheet.GetCell(address);
            if (cell?.HasFormula != true || string.IsNullOrWhiteSpace(cell.FormulaText))
                return null;

            return BuildSummary(workbook, targetSheet, address, cell, visited);
        }
        finally
        {
            visited.Remove(address);
        }
    }

    private static string FormatValue(ScalarValue value) => value switch
    {
        NumberValue number => number.Value.ToString("G15", CultureInfo.CurrentCulture),
        TextValue text => text.Value,
        BoolValue boolean => boolean.Value ? "TRUE" : "FALSE",
        ErrorValue error => error.Code,
        BlankValue => "",
        _ => value.ToString() ?? ""
    };
}
