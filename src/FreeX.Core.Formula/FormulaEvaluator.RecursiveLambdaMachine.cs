using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public sealed partial class FormulaEvaluator
{
    // This first machine covers the common scalar shape used by recursive Name Manager lambdas:
    // literals/parameters, arithmetic and comparisons, IF, and direct self-calls. It is deliberately
    // conservative. Anything outside that grammar stays on the existing evaluator and its
    // EvaluateNode depth guard until the corresponding continuation semantics are implemented.
    private const int MaxRecursiveLambdaMachineCalls = 256;
    private const int MaxRecursiveLambdaMachineFrames = 4_096;
    private const int MaxRecursiveLambdaMachineSteps = 100_000;

    private enum RecursiveLambdaFramePhase
    {
        Evaluate,
        UnaryOperand,
        BinaryLeft,
        BinaryRight,
        IfCondition,
        RecursiveArguments,
        ReturnFromLambda
    }

    private sealed class RecursiveLambdaFrame(
        FormulaNode node,
        IEvalContext context,
        RecursiveLambdaFramePhase phase = RecursiveLambdaFramePhase.Evaluate)
    {
        public FormulaNode Node { get; } = node;
        public IEvalContext Context { get; } = context;
        public RecursiveLambdaFramePhase Phase { get; set; } = phase;
        public ScalarValue? Left { get; set; }
        public List<ScalarValue>? Arguments { get; set; }
        public int NextArgument { get; set; }
    }

    private bool TryEvaluateRecursiveNamedLambda(
        LambdaValue lambda,
        string functionName,
        IReadOnlyList<FormulaNode> callArguments,
        IEvalContext callContext,
        out ScalarValue result)
    {
        result = ErrorValue.Value;

        // The machine currently starts only from a scalar call. Root arguments are evaluated by
        // the regular evaluator once, while recursive arguments are evaluated by the machine.
        // Only direct references to literal/blank cells are admitted; arrays, omitted arguments,
        // formula-backed references and nested calls fall back before value evaluation.
        if (lambda.Parameters.Count == 0 || callArguments.Count != lambda.Parameters.Count ||
            lambda.Parameters.Any(ConflictsWithR1C1Reference) ||
            lambda.Parameters.Contains(functionName, StringComparer.OrdinalIgnoreCase) ||
            callArguments.Any(argument => !IsRecursiveLambdaMachineNode(argument, null, functionName, lambda.Parameters.Count, callContext, allowIf: false, allowSelfCall: false)))
            return false;

        var parameterNames = new HashSet<string>(lambda.Parameters, StringComparer.OrdinalIgnoreCase);
        if (!IsRecursiveLambdaMachineNode(lambda.Body, parameterNames, functionName, lambda.Parameters.Count, callContext, allowIf: true, allowSelfCall: true))
            return false;
        if (!ContainsRecursiveLambdaSelfCall(lambda.Body, functionName))
            return false;

        var values = new Stack<ScalarValue>();
        var frames = new Stack<RecursiveLambdaFrame>();
        var callValues = new ScalarValue[callArguments.Count];
        for (var i = 0; i < callArguments.Count; i++)
        {
            callValues[i] = EvaluateArrayOperand(callArguments[i], callContext);
            if (!IsRecursiveLambdaMachineScalar(callValues[i]))
            {
                // Preflight rejects unsupported references, function calls, and all array-
                // producing AST nodes from root arguments. Unary/binary operators over scalar
                // literals and verified literal cells remain scalar, so this is a defensive
                // invariant, not a fallback point after a possibly effectful evaluation.
                result = ErrorValue.Value;
                return true;
            }
        }

        var activeCalls = 1;
        var initialContext = CreateRecursiveLambdaContext(lambda, callContext, callValues);
        frames.Push(new RecursiveLambdaFrame(lambda.Body, initialContext, RecursiveLambdaFramePhase.ReturnFromLambda));
        frames.Push(new RecursiveLambdaFrame(lambda.Body, initialContext));

        var steps = 0;
        while (frames.Count > 0)
        {
            // The evaluator subset is side-effect-free, so a hard heap-work bound can return
            // #NUM immediately without risking either CLR stack overflow or unbounded memory.
            if (frames.Count > MaxRecursiveLambdaMachineFrames)
            {
                result = ErrorValue.Num;
                return true;
            }

            // The step budget bounds total work, not depth. A shallow tree recursion such as
            // Fib(20) (about 22,000 calls, never more than 20 deep) exceeds it, and Excel computes
            // it, so hand it back to the existing evaluator instead of reporting #NUM. Nothing
            // evaluated so far has side effects, so re-evaluating from the start is safe.
            if (steps++ >= MaxRecursiveLambdaMachineSteps)
                return false;

            var frame = frames.Peek();
            switch (frame.Phase)
            {
                case RecursiveLambdaFramePhase.Evaluate:
                    switch (frame.Node)
                    {
                        case NumberNode number:
                            frames.Pop();
                            values.Push(NumberValueFor(number.Value));
                            break;
                        case StringNode text:
                            frames.Pop();
                            values.Push(new TextValue(text.Value));
                            break;
                        case BooleanNode boolean:
                            frames.Pop();
                            values.Push(boolean.Value ? TrueValue : FalseValue);
                            break;
                        case ErrorNode error:
                            frames.Pop();
                            values.Push(error.Error);
                            break;
                        case CellRefNode cell:
                            frames.Pop();
                            var cellValue = cell.SheetName is null
                                ? frame.Context.GetCellValue(cell.Row, cell.ColumnNumber)
                                : frame.Context.GetCellValue(cell.SheetName, cell.Row, cell.ColumnNumber);
                            values.Push(IsRecursiveLambdaMachineScalar(cellValue) ? cellValue : ErrorValue.Value);
                            break;
                        case NamedRangeNode named:
                            frames.Pop();
                            values.Push(frame.Context.TryResolveLambdaBinding(named.Name) ?? ErrorValue.Name);
                            break;
                        case UnaryOpNode unary:
                            frame.Phase = RecursiveLambdaFramePhase.UnaryOperand;
                            frames.Push(new RecursiveLambdaFrame(unary.Operand, frame.Context));
                            break;
                        case BinaryOpNode binary:
                            frame.Phase = RecursiveLambdaFramePhase.BinaryLeft;
                            frames.Push(new RecursiveLambdaFrame(binary.Left, frame.Context));
                            break;
                        case FunctionCallNode function when string.Equals(function.FunctionName, "IF", StringComparison.OrdinalIgnoreCase):
                            frame.Phase = RecursiveLambdaFramePhase.IfCondition;
                            frames.Push(new RecursiveLambdaFrame(function.Arguments[0], frame.Context));
                            break;
                        case FunctionCallNode function when string.Equals(function.FunctionName, functionName, StringComparison.OrdinalIgnoreCase):
                            frame.Arguments = new List<ScalarValue>(function.Arguments.Count);
                            frame.NextArgument = 0;
                            frame.Phase = RecursiveLambdaFramePhase.RecursiveArguments;
                            frames.Push(new RecursiveLambdaFrame(function.Arguments[0], frame.Context));
                            break;
                        default:
                            // The preflight grammar should make this unreachable. Do not silently
                            // reinterpret a newly added AST node if that grammar changes later.
                            return false;
                    }
                    break;

                case RecursiveLambdaFramePhase.UnaryOperand:
                {
                    var operand = values.Pop();
                    frames.Pop();
                    values.Push(operand is ErrorValue error
                        ? error
                        : frame.Node is UnaryOpNode unary
                            ? unary.Operator switch
                            {
                                UnaryOperator.Negate => NegateOp(operand),
                                UnaryOperator.Percent => PercentOp(operand),
                                UnaryOperator.Plus => operand,
                                _ => ErrorValue.Value
                            }
                            : ErrorValue.Value);
                    break;
                }

                case RecursiveLambdaFramePhase.BinaryLeft:
                    frame.Left = values.Pop();
                    frame.Phase = RecursiveLambdaFramePhase.BinaryRight;
                    frames.Push(new RecursiveLambdaFrame(((BinaryOpNode)frame.Node).Right, frame.Context));
                    break;

                case RecursiveLambdaFramePhase.BinaryRight:
                {
                    var right = values.Pop();
                    var binary = (BinaryOpNode)frame.Node;
                    frames.Pop();
                    values.Push(ApplyBinaryOpValues(binary, frame.Left!, right));
                    break;
                }

                case RecursiveLambdaFramePhase.IfCondition:
                {
                    var condition = values.Pop();
                    var function = (FunctionCallNode)frame.Node;
                    frames.Pop();
                    if (condition is ErrorValue error)
                    {
                        values.Push(error);
                        break;
                    }

                    bool? taken = TryCoerceCondition(condition);
                    if (taken is null)
                    {
                        values.Push(ErrorValue.Value);
                        break;
                    }

                    if (taken.Value)
                        frames.Push(new RecursiveLambdaFrame(function.Arguments[1], frame.Context));
                    else if (function.Arguments.Count == 3)
                        frames.Push(new RecursiveLambdaFrame(function.Arguments[2], frame.Context));
                    else
                        values.Push(FalseValue);
                    break;
                }

                case RecursiveLambdaFramePhase.RecursiveArguments:
                {
                    frame.Arguments!.Add(values.Pop());
                    frame.NextArgument++;
                    var function = (FunctionCallNode)frame.Node;
                    if (frame.NextArgument < function.Arguments.Count)
                    {
                        frames.Push(new RecursiveLambdaFrame(function.Arguments[frame.NextArgument], frame.Context));
                        break;
                    }

                    frames.Pop();
                    if (activeCalls >= MaxRecursiveLambdaMachineCalls)
                    {
                        values.Push(ErrorValue.Num);
                        break;
                    }

                    var recursiveContext = CreateRecursiveLambdaContext(lambda, frame.Context, frame.Arguments);
                    activeCalls++;
                    frames.Push(new RecursiveLambdaFrame(lambda.Body, recursiveContext, RecursiveLambdaFramePhase.ReturnFromLambda));
                    frames.Push(new RecursiveLambdaFrame(lambda.Body, recursiveContext));
                    break;
                }

                case RecursiveLambdaFramePhase.ReturnFromLambda:
                    frames.Pop();
                    activeCalls--;
                    break;

                default:
                    return false;
            }
        }

        if (values.Count != 1)
            return false;

        result = values.Pop();
        return true;
    }

    private IEvalContext CreateRecursiveLambdaContext(LambdaValue lambda, IEvalContext fallback, IReadOnlyList<ScalarValue> args)
    {
        var bindings = new Dictionary<string, ScalarValue>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < lambda.Parameters.Count; i++)
            bindings[lambda.Parameters[i]] = args[i];

        return new ScopedEvalContext(lambda.Closure ?? fallback, bindings, this);
    }

    private static bool IsRecursiveLambdaMachineScalar(ScalarValue value) =>
        value is NumberValue or TextValue or BoolValue or DateTimeValue or BlankValue or ErrorValue;

    private static bool ContainsRecursiveLambdaSelfCall(FormulaNode root, string functionName)
    {
        var pending = new Stack<FormulaNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            switch (pending.Pop())
            {
                case UnaryOpNode unary:
                    pending.Push(unary.Operand);
                    break;
                case BinaryOpNode binary:
                    pending.Push(binary.Left);
                    pending.Push(binary.Right);
                    break;
                case FunctionCallNode function:
                    if (string.Equals(function.FunctionName, functionName, StringComparison.OrdinalIgnoreCase))
                        return true;
                    foreach (var argument in function.Arguments)
                        pending.Push(argument);
                    break;
            }
        }

        return false;
    }

    private static bool IsRecursiveLambdaMachineNode(
        FormulaNode root,
        HashSet<string>? parameterNames,
        string functionName,
        int parameterCount,
        IEvalContext context,
        bool allowIf,
        bool allowSelfCall)
    {
        var pending = new Stack<FormulaNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            switch (pending.Pop())
            {
                case NumberNode or StringNode or BooleanNode or ErrorNode:
                    break;
                case CellRefNode cell when IsStableRecursiveLambdaCellReference(cell, context):
                    break;
                case NamedRangeNode { SheetQualifier: null } named when parameterNames?.Contains(named.Name) == true:
                    break;
                case UnaryOpNode { Operator: UnaryOperator.Negate or UnaryOperator.Percent or UnaryOperator.Plus } unary:
                    pending.Push(unary.Operand);
                    break;
                case BinaryOpNode binary:
                    pending.Push(binary.Left);
                    pending.Push(binary.Right);
                    break;
                case FunctionCallNode function when allowIf &&
                    string.Equals(function.FunctionName, "IF", StringComparison.OrdinalIgnoreCase) &&
                    function.Arguments.Count is 2 or 3:
                    foreach (var argument in function.Arguments)
                        pending.Push(argument);
                    break;
                case FunctionCallNode function when allowSelfCall &&
                    string.Equals(function.FunctionName, functionName, StringComparison.OrdinalIgnoreCase) &&
                    function.Arguments.Count == parameterCount:
                    foreach (var argument in function.Arguments)
                        pending.Push(argument);
                    break;
                default:
                    return false;
            }
        }

        return true;
    }

    private static bool IsStableRecursiveLambdaCellReference(CellRefNode reference, IEvalContext context)
    {
        if (reference.SheetName is null)
            return context.TryGetCell(reference.Row, reference.ColumnNumber)?.FormulaText is null;

        if (!context.SheetExists(reference.SheetName))
            return false;

        // SheetExists also includes external-link cache sheets. The machine only accepts a cell
        // whose source metadata can be inspected locally, so require a real workbook/current sheet
        // and then inspect the target cell through IEvalContext as well.
        var localSheet = context.CurrentWorkbook?.GetSheet(reference.SheetName);
        if (localSheet is null && context.CurrentSheet is { } currentSheet &&
            string.Equals(currentSheet.Name, reference.SheetName, StringComparison.OrdinalIgnoreCase))
            localSheet = currentSheet;
        if (localSheet is null)
            return false;

        return context.TryGetCell(reference.SheetName, reference.Row, reference.ColumnNumber)?.FormulaText is null;
    }
}
