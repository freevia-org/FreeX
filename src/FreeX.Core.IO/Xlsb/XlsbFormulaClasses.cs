namespace FreeX.Core.IO.Xlsb;

/// <summary>
/// Gives the tokens of a compiled .xlsb formula the classes Excel writes, by the rules and the
/// table <see cref="ExcelArrayFormulaClasses"/> holds for .xls: an .xlsb keeps the same token
/// classes (checked against the files Excel 365 writes for the same formulas). The class decides
/// how Excel evaluates a reference or call: {=SUM(ROW(B1:B3))} gave #VALUE! with B1:B3 a value,
/// and a newer function's argument written as a reference made Excel show SUM(TEXTBEFORE(B1:B3))
/// where the file had SUM(@...).
/// </summary>
internal static class XlsbFormulaClasses
{
    /// <summary>
    /// Sets the classes in place; leaves the tokens as they are when the formula has a token the
    /// rules do not cover (a reference expression, a table reference).
    /// </summary>
    public static void Apply(byte[] tokens, bool array, Func<int, string?> functionNameAt)
    {
        if (Parse(tokens, functionNameAt) is not { } root)
            return;
        if (array)
            ExcelArrayFormulaClasses.AssignArrayFormula(root);
        else
            ExcelArrayFormulaClasses.AssignCellFormula(root);
    }

    private static ExcelArrayFormulaClasses.Node? Parse(byte[] tokens, Func<int, string?> functionNameAt)
    {
        var stack = new Stack<ExcelArrayFormulaClasses.Node>();
        // The reference expressions a PtgMemFunc wraps: where each ends, and the wrapping token.
        var wrapped = new List<(int End, int Offset)>();
        var index = 0;
        while (index < tokens.Length)
        {
            for (var i = wrapped.Count - 1; i >= 0; i--)
            {
                if (wrapped[i].End != index)
                    continue;
                if (stack.Count == 0 || stack.Peek().Kind != ExcelArrayFormulaClasses.NodeKind.ReferenceOperator)
                    return null;
                var memFunc = wrapped[i].Offset;
                stack.Peek().SetClass = cls => SetClass(tokens, memFunc, cls);
                wrapped.RemoveAt(i);
            }

            var token = tokens[index];
            var offset = index;
            switch (token)
            {
                case >= 0x03 and <= 0x0E: // binary operators
                    if (!Operator(stack, 2, ExcelArrayFormulaClasses.NodeKind.Operator))
                        return null;
                    index++;
                    continue;
                case 0x0F or 0x10 or 0x11: // intersection, union, range
                    if (!Operator(stack, 2, ExcelArrayFormulaClasses.NodeKind.ReferenceOperator))
                        return null;
                    index++;
                    continue;
                case 0x12 or 0x13 or 0x14: // unary plus, minus, percent
                    if (!Operator(stack, 1, ExcelArrayFormulaClasses.NodeKind.Operator))
                        return null;
                    index++;
                    continue;
                case 0x15: // parentheses
                    index++;
                    continue;
                case 0x16: // missing argument
                    stack.Push(Constant());
                    index++;
                    continue;
                case 0x17: // string
                    if (index + 3 > tokens.Length)
                        return null;
                    stack.Push(Constant());
                    index += 3 + 2 * (tokens[index + 1] | (tokens[index + 2] << 8));
                    continue;
                case 0x19: // attribute
                {
                    if (index + 4 > tokens.Length)
                        return null;
                    var flags = tokens[index + 1];
                    if ((flags & 0x10) != 0)
                    {
                        if (stack.Count == 0)
                            return null;
                        var summed = new ExcelArrayFormulaClasses.Node { Kind = ExcelArrayFormulaClasses.NodeKind.AttrSum };
                        summed.Arguments.Add(stack.Pop());
                        stack.Push(summed);
                    }
                    index += (flags & 0x04) != 0 ? 4 + 2 * ((tokens[index + 2] | (tokens[index + 3] << 8)) + 1) : 4;
                    continue;
                }
                case 0x1C or 0x1D: // error, bool
                    stack.Push(Constant());
                    index += 2;
                    continue;
                case 0x1E: // integer
                    stack.Push(Constant());
                    index += 3;
                    continue;
                case 0x1F: // number
                    stack.Push(Constant());
                    index += 9;
                    continue;
            }

            if (token < 0x20 || token >= 0x80)
                return null; // an extended token (a table reference) or one the rules do not cover
            if ((token & 0x1F) == 0x09) // PtgMemFunc: a reference expression follows
            {
                if (index + 3 > tokens.Length)
                    return null;
                wrapped.Add((index + 3 + (tokens[index + 1] | (tokens[index + 2] << 8)), offset));
                index += 3;
                continue;
            }
            var size = (token & 0x1F) switch
            {
                0x00 => 15, // array constant
                0x01 => 3, // function
                0x02 => 4, // function with a variable argument count
                0x03 => 5, // name
                0x04 or 0x0A or 0x0C => 7, // reference
                0x05 or 0x0B or 0x0D => 13, // area
                0x19 => 7, // name of another workbook or add-in
                0x1A or 0x1C => 9, // 3-D reference
                0x1B or 0x1D => 15, // 3-D area
                _ => 0, // a reference expression (PtgMem*): left as compiled
            };
            if (size == 0 || index + size > tokens.Length)
                return null;

            switch (token & 0x1F)
            {
                case 0x01:
                {
                    var function = tokens[index + 1] | (tokens[index + 2] << 8);
                    if (!Function(stack, tokens, offset, function, FixedArity(function), functionNameAt))
                        return null;
                    break;
                }
                case 0x02:
                    if (!Function(stack, tokens, offset, tokens[index + 2] | (tokens[index + 3] << 8), tokens[index + 1], functionNameAt))
                        return null;
                    break;
                default:
                {
                    var name = (token & 0x1F) == 0x03 ? functionNameAt(BitConverter.ToInt32(tokens, index + 1)) : null;
                    stack.Push(new ExcelArrayFormulaClasses.Node
                    {
                        Kind = ExcelArrayFormulaClasses.NodeKind.Operand,
                        SetClass = cls => SetClass(tokens, offset, cls),
                        Name = name,
                    });
                    break;
                }
            }

            index += size;
        }

        foreach (var (end, memFunc) in wrapped)
        {
            if (end != index || stack.Count == 0 || stack.Peek().Kind != ExcelArrayFormulaClasses.NodeKind.ReferenceOperator)
                return null;
            stack.Peek().SetClass = cls => SetClass(tokens, memFunc, cls);
        }

        return stack.Count == 1 ? stack.Pop() : null;
    }

    private static ExcelArrayFormulaClasses.Node Constant() => new() { Kind = ExcelArrayFormulaClasses.NodeKind.Operand };

    private static bool Operator(Stack<ExcelArrayFormulaClasses.Node> stack, int count, ExcelArrayFormulaClasses.NodeKind kind)
    {
        if (stack.Count < count)
            return false;
        var node = new ExcelArrayFormulaClasses.Node { Kind = kind };
        var operands = new ExcelArrayFormulaClasses.Node[count];
        for (var operand = count - 1; operand >= 0; operand--)
            operands[operand] = stack.Pop();
        node.Arguments.AddRange(operands);
        stack.Push(node);
        return true;
    }

    private static bool Function(
        Stack<ExcelArrayFormulaClasses.Node> stack, byte[] tokens, int offset, int function, int count, Func<int, string?> functionNameAt)
    {
        if (count < 0 || stack.Count < count)
            return false;
        var operands = new ExcelArrayFormulaClasses.Node[count];
        for (var operand = count - 1; operand >= 0; operand--)
            operands[operand] = stack.Pop();
        var namedCall = function == XlsbFunctionTable.NamedCallIndex;
        var name = namedCall
            ? operands.Length > 0 ? operands[0].Name : null
            : XlsbFunctionTable.TryGetByIndex(function, out var info) ? info.Name : null;
        var node = new ExcelArrayFormulaClasses.Node
        {
            Kind = ExcelArrayFormulaClasses.NodeKind.Function,
            FunctionName = name is null ? null : ExcelArrayFormulaClasses.StripStoragePrefix(name),
            FunctionIndex = namedCall ? -1 : function,
            IsNamedCall = namedCall,
            SetClass = cls => SetClass(tokens, offset, cls),
        };
        node.Arguments.AddRange(operands);
        stack.Push(node);
        return true;
    }

    private static int FixedArity(int function) =>
        XlsbFunctionTable.TryGetByIndex(function, out var info) && info.IsFixedArity ? info.MinArguments : -1;

    private static void SetClass(byte[] tokens, int offset, char cls) =>
        tokens[offset] = (byte)((tokens[offset] & 0x9F) | cls switch { 'R' => 0x20, 'V' => 0x40, _ => 0x60 });
}
