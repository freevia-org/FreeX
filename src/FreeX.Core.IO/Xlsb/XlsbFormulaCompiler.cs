namespace FreeX.Core.IO.Xlsb;

/// <summary>Where a formula lives; decides the root token class and how relative references are stored.</summary>
internal enum XlsbFormulaKind
{
    /// <summary>A cell formula: value-class result, references stored as absolute indexes.</summary>
    Cell,
    /// <summary>An array (CSE / spilled) formula: array-class result.</summary>
    Array,
    /// <summary>A defined name: reference-class result.</summary>
    Name,
    /// <summary>Data validation: reference-class result, relative references as offsets from the range's top-left cell.</summary>
    DataValidation,
    /// <summary>Conditional formatting: value-class result, relative references as offsets.</summary>
    ConditionalFormat,
    /// <summary>A shared formula (BrtShrFmla): value-class result, relative references as offsets from the anchor cell.</summary>
    Shared,
}

/// <summary>A compiled formula: the token stream (rgce) and its extra data (rgcb).</summary>
internal sealed record XlsbCompiledFormula(byte[] Tokens, byte[] ExtraData);

/// <summary>Workbook-level lookups the formula compiler and decompiler share.</summary>
internal interface IXlsbFormulaWorkbook
{
    /// <summary>0-based tab index of a sheet, or -1.</summary>
    int GetSheetIndex(string sheetName);

    string GetSheetName(int sheetIndex);

    /// <summary>Index into the BrtExternSheet table for a sheet span of this workbook.</summary>
    int GetExternSheetIndex(int firstSheet, int lastSheet);

    /// <summary>The sheet span an extern-sheet index refers to; false when it is not a sheet of this workbook.</summary>
    bool TryGetExternSheet(int externSheetIndex, out int firstSheet, out int lastSheet);
    bool IsDeletedSheet(int externSheetIndex);

    /// <summary>True when an extern-sheet index refers to another workbook or an add-in, not this workbook.</summary>
    bool IsOtherWorkbook(int externSheetIndex) => false;

    /// <summary>A workbook this one links to, by the number formulas give it ([1]); null when there is none.</summary>
    XlsbExternalBook? FindLinkedBook(int number) => null;

    /// <summary>Index into the BrtExternSheet table for sheets of a linked workbook; -2 for both names the workbook itself.</summary>
    int GetLinkedSheetIndex(int book, int firstSheet, int lastSheet) =>
        throw new XlsbFormulaException("External workbook references are not supported in .xlsb formulas.");

    /// <summary>The linked workbook and its sheet span an extern-sheet index refers to, when it is another workbook.</summary>
    bool TryGetExternalSheet(int externSheetIndex, out XlsbExternalBook book, out int firstSheet, out int lastSheet);

    /// <summary>
    /// 1-based index of a defined name (sheet-scoped first, then workbook-scoped). When the name is not
    /// defined, adds it so the formula can still refer to it, as Excel does.
    /// </summary>
    int GetOrAddNameIndex(string name, int scopeSheet);

    /// <summary>Whether the sheet is an Excel 4.0 macro sheet, whose formulas can call macro functions.</summary>
    bool IsMacroSheet(int sheetIndex) => false;

    /// <summary>1-based index of the hidden name a named function call goes through.</summary>
    int GetOrAddFunctionNameIndex(string functionName);

    /// <summary>1-based index of the hidden name a LET/LAMBDA parameter ("_xlpm.x") is stored as.</summary>
    int GetOrAddParameterNameIndex(string parameterName);

    /// <summary>1-based index of an existing (non-function) defined name visible from the sheet, or null.</summary>
    int? FindDefinedName(string name, int sheetIndex);

    /// <summary>The name for a 1-based name index.</summary>
    bool TryGetName(int nameIndex, out string name, out int scopeSheet, out bool isFunction);

    /// <summary>A table by name (display name), or null.</summary>
    XlsbTableInfo? FindTable(string tableName);

    /// <summary>A table by its idList, or null.</summary>
    XlsbTableInfo? FindTable(int id);

    /// <summary>Resolves a structured reference to its cells when the table cannot be referenced natively.</summary>
    bool TryResolveStructuredReference(string tableName, string specifier, int formulaRow, out int sheetIndex, out XlsbCellRange range);
}

/// <summary>
/// Compiles OOXML formula text into BIFF12 parsed-formula tokens ([MS-XLSB] 2.2.2 / 2.5.97), the way
/// Excel stores them in .xlsb: reverse Polish token order, operand classes (reference / value /
/// array) chosen from each function's parameter classes, tAttrIf/tAttrSkip/tAttrChoose jump
/// tokens for IF and CHOOSE, tAttrVolatile for volatile formulas, PtgParen for parentheses written
/// in the text, and calls to functions newer than the Ftab table through hidden "_xlfn." names.
/// </summary>
internal sealed class XlsbFormulaCompiler
{
    private const byte ClassRef = 0x20;
    private const byte ClassValue = 0x40;
    private const byte ClassArray = 0x60;

    private readonly IXlsbFormulaWorkbook _workbook;
    private readonly XlsbFormulaKind _kind;
    private readonly int _sheetIndex;
    private readonly int _baseRow;
    private readonly int _baseColumn;
    private readonly XlsbRecordBuilder _tokens = new();

    // The functions this formula calls by name, by the index of the name token that calls them.
    private readonly Dictionary<int, string> _functionNames = [];
    private readonly XlsbRecordBuilder _extra = new();
    private bool _isVolatile;

    // LET / LAMBDA parameter names in scope, innermost last.
    private readonly List<HashSet<string>> _parameterScopes = [];

    private XlsbFormulaCompiler(IXlsbFormulaWorkbook workbook, XlsbFormulaKind kind, int sheetIndex, int baseRow, int baseColumn)
    {
        _workbook = workbook;
        _kind = kind;
        _sheetIndex = sheetIndex;
        _baseRow = baseRow;
        _baseColumn = baseColumn;
    }

    private bool RelativeAsOffset => _kind is XlsbFormulaKind.DataValidation or XlsbFormulaKind.ConditionalFormat or XlsbFormulaKind.Shared;

    /// <summary>Compiles <paramref name="formula"/>; throws <see cref="XlsbFormulaException"/> when it cannot be stored.</summary>
    public static XlsbCompiledFormula Compile(
        string formula,
        IXlsbFormulaWorkbook workbook,
        XlsbFormulaKind kind,
        int sheetIndex,
        int baseRow = 0,
        int baseColumn = 0)
    {
        var expr = XlsbFormulaTextParser.Parse(formula);
        var compiler = new XlsbFormulaCompiler(workbook, kind, sheetIndex, baseRow, baseColumn);
        var (rootClass, forceArray) = kind switch
        {
            XlsbFormulaKind.Array => (ClassArray, true),
            XlsbFormulaKind.Name or XlsbFormulaKind.DataValidation => (ClassRef, false),
            _ => (ClassValue, false),
        };
        compiler.Emit(expr, rootClass, forceArray);

        var tokens = compiler._tokens.ToArray();
        // The classes Excel gives each reference and call, by the function's arguments (checked
        // against the files Excel writes); the compiler's own choices stay where they do not apply.
        if (kind is XlsbFormulaKind.Cell or XlsbFormulaKind.Shared or XlsbFormulaKind.Array)
        {
            XlsbFormulaClasses.Apply(
                tokens,
                array: kind == XlsbFormulaKind.Array,
                index => compiler._functionNames.TryGetValue(index, out var called) ? called : null);
        }

        if (compiler._isVolatile)
        {
            // tAttrVolatile leads the token stream of a formula that calls a volatile function.
            tokens = [0x19, 0x01, 0x00, 0x00, .. tokens];
        }

        return new XlsbCompiledFormula(tokens, compiler._extra.ToArray());
    }

    private void Emit(XlsbExpr expr, byte cls, bool forceArray)
    {
        switch (expr)
        {
            case XlsbNumberExpr number:
                EmitNumber(number.Value);
                break;
            case XlsbStringExpr text:
                if (text.Value.Length > 255)
                    throw new XlsbFormulaException("A text value in a formula can be at most 255 characters long.");
                _tokens.U8(0x17).ShortString(text.Value);
                break;
            case XlsbBoolExpr boolean:
                _tokens.U8(0x1D).U8(boolean.Value ? 1 : 0);
                break;
            case XlsbErrorExpr error:
                _tokens.U8(0x1C).U8(error.Code);
                break;
            case XlsbMissingExpr:
                _tokens.U8(0x16);
                break;
            case XlsbArrayExpr array:
                EmitArray(array, cls == ClassRef ? ClassArray : cls);
                break;
            case XlsbCellRefExpr cell:
                EmitCellReference(cell, cls);
                break;
            case XlsbAreaRefExpr area:
                EmitAreaReference(area, cls);
                break;
            case XlsbRefErrorExpr refError:
                _tokens.U8(0x1C | cls).U16(ExternSheetFor(refError.Sheet)).Zeros(6);
                break;
            case XlsbNameExpr name:
                EmitName(name, cls);
                break;
            case XlsbStructuredRefExpr structured:
                EmitStructuredReference(structured, cls);
                break;
            case XlsbFunctionExpr function:
                EmitFunction(function, cls, forceArray);
                break;
            case XlsbCallExpr call:
            {
                // As Excel writes LAMBDA(x,x*2)(3): the function, the arguments, then PtgFuncVar
                // with index 255 and the argument count + 1, the same as a call by name.
                if (call.Arguments.Count + 1 > 255)
                    throw new XlsbFormulaException("Too many function arguments.");
                Emit(call.Callee, ClassValue, forceArray);
                foreach (var argument in call.Arguments)
                    Emit(argument, forceArray ? ClassArray : ClassRef, forceArray);
                var callClass = forceArray ? ClassArray : cls == ClassRef ? ClassValue : cls;
                _tokens.U8(0x02 | callClass).U8(call.Arguments.Count + 1).U16(XlsbFunctionTable.NamedCallIndex);
                break;
            }
            case XlsbParenExpr paren:
                Emit(paren.Inner, cls, forceArray);
                _tokens.U8(0x15);
                break;
            case XlsbUnaryExpr unary:
                Emit(unary.Operand, OperandClass(forceArray), forceArray);
                _tokens.U8((byte)unary.Operator);
                break;
            case XlsbBinaryExpr binary:
                EmitBinary(binary, cls, forceArray);
                break;
            default:
                throw new XlsbFormulaException("Unsupported formula element.");
        }
    }

    private static byte OperandClass(bool forceArray) => forceArray ? ClassArray : ClassValue;

    private void EmitNumber(double value)
    {
        if (value >= 0 && value <= ushort.MaxValue && value == Math.Floor(value) && !(value == 0 && double.IsNegative(value)))
            _tokens.U8(0x1E).U16((int)value);
        else
            _tokens.U8(0x1F).F64(value);
    }

    private void EmitBinary(XlsbBinaryExpr binary, byte cls, bool forceArray)
    {
        if (binary.Operator is XlsbBinaryOperator.Range or XlsbBinaryOperator.Union or XlsbBinaryOperator.Intersect)
        {
            // A reference expression: wrap it in PtgMemFunc so Excel knows the size of the
            // sub-expression it can evaluate lazily.
            var start = _tokens.Length;
            _tokens.U8(0x29).U16(0); // PtgMemFunc (reference class); cce patched below
            EmitReferenceOperator(binary);
            var cce = _tokens.Length - start - 3;
            PatchU16(start + 1, cce);
            if (cls != ClassRef)
                SetClass(start, cls);
            return;
        }

        var operandClass = OperandClass(forceArray);
        Emit(binary.Left, operandClass, forceArray);
        Emit(binary.Right, operandClass, forceArray);
        _tokens.U8((byte)binary.Operator);
    }

    private void EmitReferenceOperator(XlsbBinaryExpr binary)
    {
        EmitReferenceOperand(binary.Left);
        EmitReferenceOperand(binary.Right);
        _tokens.U8((byte)binary.Operator);
    }

    private void EmitReferenceOperand(XlsbExpr operand)
    {
        if (operand is XlsbBinaryExpr { Operator: XlsbBinaryOperator.Range or XlsbBinaryOperator.Union or XlsbBinaryOperator.Intersect } nested)
            EmitReferenceOperator(nested);
        else
            Emit(operand, ClassRef, false);
    }

    private void SetClass(int tokenOffset, byte cls) =>
        _tokens.SetU8(tokenOffset, (_tokens.AsSpan()[tokenOffset] & 0x9F) | cls);

    private void PatchU16(int offset, int value) => _tokens.SetU16(offset, value);

    private int ExternSheetFor(XlsbSheetSpec sheet)
    {
        if (sheet.Book > 0)
        {
            var book = LinkedBook(sheet.Book);
            var firstLinked = LinkedSheet(book, sheet.FirstSheet);
            var lastLinked = sheet.LastSheet is null ? firstLinked : LinkedSheet(book, sheet.LastSheet);
            if (lastLinked < firstLinked)
                (firstLinked, lastLinked) = (lastLinked, firstLinked);
            return _workbook.GetLinkedSheetIndex(sheet.Book, firstLinked, lastLinked);
        }

        var first = _workbook.GetSheetIndex(sheet.FirstSheet);
        var last = sheet.LastSheet is null ? first : _workbook.GetSheetIndex(sheet.LastSheet);
        if (first < 0 || last < 0)
            throw new XlsbFormulaException($"The formula refers to a sheet that does not exist ({sheet.FirstSheet}).");
        if (last < first)
            (first, last) = (last, first);
        return _workbook.GetExternSheetIndex(first, last);
    }

    // A name of a linked workbook: PtgNameX through the entry for the workbook itself, and the
    // name's place in the link's list, as Excel writes it. An .xlsx link may leave out the sheet a
    // name belongs to, so a name of that spelling in any scope is the next choice.
    private void EmitLinkedName(XlsbSheetSpec linked, string name, byte cls)
    {
        var book = LinkedBook(linked.Book);
        var scope = linked.FirstSheet.Length == 0 ? -1 : LinkedSheet(book, linked.FirstSheet);
        var index = book.Names.FindIndex(candidate => candidate.SheetIndex == scope &&
            string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
            index = book.Names.FindIndex(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
            throw new XlsbFormulaException($"The linked workbook's name {name} is not in the link.");
        _tokens.U8(0x19 | cls).U16(_workbook.GetLinkedSheetIndex(linked.Book, -2, -2)).I32(index + 1);
    }

    private XlsbExternalBook LinkedBook(int number) =>
        _workbook.FindLinkedBook(number)
        ?? throw new XlsbFormulaException($"The formula refers to linked workbook [{number}], which the workbook has no link for.");

    private static int LinkedSheet(XlsbExternalBook book, string sheetName)
    {
        var index = book.SheetNames.FindIndex(name => string.Equals(name, sheetName, StringComparison.OrdinalIgnoreCase));
        return index >= 0
            ? index
            : throw new XlsbFormulaException($"The linked workbook has no sheet {sheetName}.");
    }

    // RgceLoc / RgceLocRel: row (4 bytes), column (14 bits) with relative flags in the top bits.
    private void WritePoint(XlsbRecordBuilder builder, XlsbRefPoint point, bool asOffset)
    {
        var row = point.Row;
        var column = point.Column;
        if (asOffset && !point.RowAbsolute)
            row -= _baseRow;
        if (asOffset && !point.ColumnAbsolute)
            column -= _baseColumn;
        // Offsets are stored modulo the sheet size: 20 bits of row, 14 bits of column.
        builder.I32(asOffset && !point.RowAbsolute ? row & 0xFFFFF : row);
        builder.U16((column & 0x3FFF) | (point.ColumnAbsolute ? 0 : 0x4000) | (point.RowAbsolute ? 0 : 0x8000));
    }

    private void EmitCellReference(XlsbCellRefExpr cell, byte cls)
    {
        if (cell.Sheet is not null)
        {
            _tokens.U8(0x1A | cls).U16(ExternSheetFor(cell.Sheet));
            WritePoint(_tokens, cell.Point, RelativeAsOffset);
            return;
        }

        var relative = !cell.Point.RowAbsolute || !cell.Point.ColumnAbsolute;
        if (RelativeAsOffset && relative)
        {
            _tokens.U8(0x0C | cls); // PtgRefN
            WritePoint(_tokens, cell.Point, asOffset: true);
            return;
        }

        _tokens.U8(0x04 | cls);
        WritePoint(_tokens, cell.Point, asOffset: false);
    }

    private void EmitAreaReference(XlsbAreaRefExpr area, byte cls)
    {
        var first = area.First;
        var last = area.Last;
        if (area.Sheet is not null)
        {
            _tokens.U8(0x1B | cls).U16(ExternSheetFor(area.Sheet));
            WriteArea(first, last, RelativeAsOffset);
            return;
        }

        var relative = !first.RowAbsolute || !first.ColumnAbsolute || !last.RowAbsolute || !last.ColumnAbsolute;
        if (RelativeAsOffset && relative)
        {
            _tokens.U8(0x0D | cls); // PtgAreaN
            WriteArea(first, last, asOffset: true);
            return;
        }

        _tokens.U8(0x05 | cls);
        WriteArea(first, last, asOffset: false);
    }

    // RgceArea: first row, last row (4 bytes each), first column, last column (2 bytes each with flags).
    private void WriteArea(XlsbRefPoint first, XlsbRefPoint last, bool asOffset)
    {
        int Row(XlsbRefPoint p) => asOffset && !p.RowAbsolute ? p.Row - _baseRow : p.Row;
        int Col(XlsbRefPoint p) => asOffset && !p.ColumnAbsolute ? p.Column - _baseColumn : p.Column;
        int Flags(XlsbRefPoint p) => (p.ColumnAbsolute ? 0 : 0x4000) | (p.RowAbsolute ? 0 : 0x8000);

        int Stored(XlsbRefPoint p) => asOffset && !p.RowAbsolute ? Row(p) & 0xFFFFF : Row(p);
        _tokens.I32(Stored(first)).I32(Stored(last));
        _tokens.U16((Col(first) & 0x3FFF) | Flags(first));
        _tokens.U16((Col(last) & 0x3FFF) | Flags(last));
    }

    private void EmitName(XlsbNameExpr name, byte cls)
    {
        if (name.Sheet is null && IsParameter(name.Name))
        {
            EmitParameter(name.Name, cls);
            return;
        }
        if (name.Name.StartsWith(ParameterPrefix, StringComparison.OrdinalIgnoreCase))
            throw new XlsbFormulaException($"The LET/LAMBDA parameter {name.Name[ParameterPrefix.Length..]} is used outside its LET or LAMBDA.");

        if (name.Sheet is { Book: > 0 } linked)
        {
            EmitLinkedName(linked, name.Name, cls);
            return;
        }

        if (name.Sheet is not null)
        {
            var sheet = _workbook.GetSheetIndex(name.Sheet.FirstSheet);
            if (sheet < 0)
                throw new XlsbFormulaException($"The formula refers to a sheet that does not exist ({name.Sheet.FirstSheet}).");
            var index = _workbook.GetOrAddNameIndex(name.Name, sheet);
            // PtgNameX: extern-sheet index + 1-based name index.
            _tokens.U8(0x19 | cls).U16(_workbook.GetExternSheetIndex(sheet, sheet)).I32(index);
            return;
        }

        _tokens.U8(0x03 | cls).I32(_workbook.GetOrAddNameIndex(name.Name, _sheetIndex));
    }

    private void EmitStructuredReference(XlsbStructuredRefExpr structured, byte cls)
    {
        // A table stored in the file is referred to natively (PtgList), so the reference keeps
        // following the table as it grows.
        if (_workbook.FindTable(structured.TableName) is { IsNative: true } table &&
            XlsbStructuredReference.TryParseList(table, structured.Specifier, out var list))
        {
            var dataType = cls switch
            {
                ClassRef => 0,
                ClassArray => 2,
                _ => 1,
            };
            var flags = list.Columns | list.RowType << 2 | dataType << 10;
            _tokens.U8(0x18).U8(0x19)
                .U16(_workbook.GetExternSheetIndex(table.SheetIndex, table.SheetIndex))
                .U16(flags)
                .I32(table.Id)
                .U16(list.FirstColumn)
                .U16(list.LastColumn);
            return;
        }

        var formulaRow = _kind == XlsbFormulaKind.Cell || _kind == XlsbFormulaKind.Array ? _baseRow : -1;
        if (!_workbook.TryResolveStructuredReference(structured.TableName, structured.Specifier, formulaRow, out var sheet, out var range))
            throw new XlsbFormulaException($"The table reference {structured.TableName}{structured.Specifier} cannot be stored in .xlsb.");

        var first = new XlsbRefPoint(range.FirstRow, range.FirstColumn, true, true);
        var last = new XlsbRefPoint(range.LastRow, range.LastColumn, true, true);
        var sheetSpec = new XlsbSheetSpec(_workbook.GetSheetName(sheet), null);
        if (range.IsSingleCell)
            EmitCellReference(new XlsbCellRefExpr(sheetSpec, first), cls);
        else
            EmitAreaReference(new XlsbAreaRefExpr(sheetSpec, first, last), cls);
    }

    private void EmitFunction(XlsbFunctionExpr function, byte cls, bool forceArray)
    {
        var name = function.Name;
        var bareName = StripPrefix(name);

        if (bareName.Equals("LAMBDA", StringComparison.OrdinalIgnoreCase) ||
            bareName.Equals("LET", StringComparison.OrdinalIgnoreCase))
        {
            EmitLetOrLambda(function, bareName.ToUpperInvariant(), cls, forceArray);
            return;
        }

        if (function.Linked is { } linked)
        {
            // A function of a linked workbook or an add-in: its name, the arguments, then
            // PtgFuncVar with index 255 and the argument count + 1.
            if (function.Arguments.Count + 1 > 255)
                throw new XlsbFormulaException("Too many function arguments.");
            EmitLinkedName(linked, function.Name, ClassRef);
            foreach (var argument in function.Arguments)
                Emit(argument, forceArray ? ClassArray : ClassRef, forceArray);
            var linkedClass = forceArray ? ClassArray : cls == ClassRef ? ClassValue : cls;
            _tokens.U8(0x02 | linkedClass).U8(function.Arguments.Count + 1).U16(XlsbFunctionTable.NamedCallIndex);
            return;
        }

        if (XlsbFunctionTable.TryGetByName(bareName, out var info) ||
            _workbook.IsMacroSheet(_sheetIndex) && XlsbMacroFunctionTable.TryGetByName(bareName, out info))
        {
            EmitBuiltInFunction(function, info, cls, forceArray);
            return;
        }

        // A function Excel stores by name: "_xlfn." functions newer than the Ftab table, add-in
        // functions and VBA functions. The name token comes first, then the arguments, then
        // PtgFuncVar with index 255 and the argument count + 1.
        var argumentCount = function.Arguments.Count + 1;
        if (argumentCount > 255)
            throw new XlsbFormulaException("Too many function arguments.");

        // A LET or LAMBDA parameter holding a LAMBDA is called through its hidden "_xlpm." name:
        // LET(f,LAMBDA(n,n+1),f(5)).
        if (bareName.Length == name.Length && IsParameter(name) && !FreeX.Core.Formula.BuiltInFunctions.Exists(ParameterName(name)))
        {
            _tokens.U8(0x23).I32(_workbook.GetOrAddParameterNameIndex(ParameterPrefix + ParameterName(name)));
            foreach (var argument in function.Arguments)
                Emit(argument, forceArray ? ClassArray : ClassRef, forceArray);
            var callClass = forceArray ? ClassArray : cls == ClassRef ? ClassValue : cls;
            _tokens.U8(0x02 | callClass).U8(argumentCount).U16(XlsbFunctionTable.NamedCallIndex);
            return;
        }

        // An Excel function written without its storage prefix still needs it in the file; a
        // function Excel stores bare (JIS, a user-defined or add-in function) keeps its name.
        if (bareName.Length == name.Length && ExcelFunctionPrefixes.ForBinary(name) is { Length: > 0 } prefix)
            name = prefix + name.ToUpperInvariant();

        // A LAMBDA kept in a defined name is called through that name.
        int nameIndex;
        if (bareName.Length == name.Length && _workbook.FindDefinedName(name, _sheetIndex) is { } definedIndex)
        {
            nameIndex = definedIndex; // a LAMBDA in a name: called as a user-defined function
        }
        else
        {
            nameIndex = _workbook.GetOrAddFunctionNameIndex(name);
            _functionNames[nameIndex] = name;
        }
        _tokens.U8(0x23).I32(nameIndex);
        foreach (var argument in function.Arguments)
            Emit(argument, forceArray ? ClassArray : ClassRef, forceArray);
        // Where a reference is expected, a function that returns one gives a reference, as Excel
        // stores it: value class is shown as SUM(@IFS(...)), and as #NULL! in XLOOKUP(...):B3.
        var resultClass = forceArray ? ClassArray
            : cls == ClassRef ? NamedCallClassWhereReferenceExpected(StripPrefix(name))
            : cls;
        _tokens.U8(0x02 | resultClass).U8(argumentCount).U16(XlsbFunctionTable.NamedCallIndex);
    }

    private static byte NamedCallClassWhereReferenceExpected(string name) =>
        NamedFunctionsReturningReferences.Contains(name) ? ClassRef
        : NamedFunctionsReturningArrays.Contains(name) ? ClassArray
        : ClassValue;

    // The functions Excel calls by name that return a reference, and those that return an array,
    // read from the classes Excel 365 writes for each of them inside SUM(...).
    private static readonly HashSet<string> NamedFunctionsReturningReferences = new(StringComparer.OrdinalIgnoreCase)
    {
        "DROP", "IFS", "REDUCE", "SWITCH", "TAKE", "TRIMRANGE", "XLOOKUP",
    };

    private static readonly HashSet<string> NamedFunctionsReturningArrays = new(StringComparer.OrdinalIgnoreCase)
    {
        "BYCOL", "BYROW", "CHOOSECOLS", "CHOOSEROWS", "EXPAND", "FIELDVALUE", "FILTER", "GROUPBY", "HSTACK",
        "MAKEARRAY", "MAP", "MODE.MULT", "MUNIT", "PIVOTBY", "RANDARRAY", "REGEXEXTRACT", "SCAN", "SEQUENCE",
        "SORT", "SORTBY", "STOCKHISTORY", "TEXTSPLIT", "TOCOL", "TOROW", "UNIQUE", "VSTACK", "WRAPCOLS", "WRAPROWS",
    };

    private const string ParameterPrefix = "_xlpm.";

    private static string ParameterName(string name) =>
        name.StartsWith(ParameterPrefix, StringComparison.OrdinalIgnoreCase) ? name[ParameterPrefix.Length..] : name;

    private bool IsParameter(string name)
    {
        var bare = ParameterName(name);
        for (var i = _parameterScopes.Count - 1; i >= 0; i--)
        {
            if (_parameterScopes[i].Contains(bare))
                return true;
        }
        return false;
    }

    /// <summary>A LET/LAMBDA parameter is a PtgName to a hidden "_xlpm." name, as Excel stores it.</summary>
    private void EmitParameter(string name, byte cls) =>
        _tokens.U8(0x03 | cls).I32(_workbook.GetOrAddParameterNameIndex(ParameterPrefix + ParameterName(name)));

    /// <summary>
    /// LET(name1, value1, ..., body) and LAMBDA(param1, ..., body): stored like any newer function
    /// (a call through the hidden "_xlfn." name), with every parameter -- where it is declared and
    /// where it is used -- written as a reference to a hidden "_xlpm." name.
    /// </summary>
    private void EmitLetOrLambda(XlsbFunctionExpr function, string kind, byte cls, bool forceArray)
    {
        var args = function.Arguments;
        if (kind == "LET" ? args.Count < 3 || args.Count % 2 == 0 : args.Count < 1)
            throw new XlsbFormulaException($"{kind} has the wrong number of arguments.");
        if (args.Count + 1 > 255)
            throw new XlsbFormulaException("Too many function arguments.");

        static string DeclaredName(XlsbExpr expr) => expr is XlsbNameExpr { Sheet: null } name
            ? ParameterName(name.Name)
            : throw new XlsbFormulaException("A LET or LAMBDA parameter must be a plain name.");

        var letOrLambda = _workbook.GetOrAddFunctionNameIndex(XlsbFunctionTable.FuturePrefix + kind);
        _functionNames[letOrLambda] = kind;
        _tokens.U8(0x23).I32(letOrLambda);
        var scope = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _parameterScopes.Add(scope);
        try
        {
            var argumentClass = forceArray ? ClassArray : ClassRef;
            if (kind == "LET")
            {
                // Each name is visible to the values after it and to the body.
                for (var i = 0; i + 1 < args.Count; i += 2)
                {
                    var declared = DeclaredName(args[i]);
                    EmitParameter(declared, ClassRef);
                    Emit(args[i + 1], argumentClass, forceArray);
                    scope.Add(declared);
                }
            }
            else
            {
                for (var i = 0; i < args.Count - 1; i++)
                {
                    var declared = DeclaredName(args[i]);
                    EmitParameter(declared, ClassRef);
                    scope.Add(declared);
                }
            }
            Emit(args[^1], argumentClass, forceArray);
        }
        finally
        {
            _parameterScopes.RemoveAt(_parameterScopes.Count - 1);
        }
        var resultClass = forceArray ? ClassArray : cls == ClassRef ? ClassValue : cls;
        _tokens.U8(0x02 | resultClass).U8(args.Count + 1).U16(XlsbFunctionTable.NamedCallIndex);
    }

    private static string StripPrefix(string name)
    {
        foreach (var prefix in new[] { "_xlfn._xlws.", "_xlfn.", "_xlws." })
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return name[prefix.Length..];
        }
        return name;
    }

    private void EmitBuiltInFunction(XlsbFunctionExpr function, XlsbFunctionInfo info, byte cls, bool forceArray)
    {
        var args = function.Arguments;
        if (args.Count < info.MinArguments || args.Count > info.MaxArguments)
            throw new XlsbFormulaException($"{info.Name} has the wrong number of arguments.");

        if (info.IsVolatile)
            _isVolatile = true;

        var resultClass = ResultClass(info, cls, forceArray);

        if (info.Index == 1 && args.Count >= 2) // IF
        {
            EmitIf(args, info, resultClass, forceArray);
            return;
        }
        if (info.Index == 100) // CHOOSE
        {
            EmitChoose(args, info, resultClass, forceArray);
            return;
        }

        for (var i = 0; i < args.Count; i++)
            EmitArgument(args[i], info, i, forceArray);
        EmitFunctionToken(info, args.Count, resultClass);
    }

    private static byte ResultClass(XlsbFunctionInfo info, byte cls, bool forceArray)
    {
        if (forceArray)
            return ClassArray;
        // Where a reference is expected, a function that returns a reference or an array gives
        // one, as Excel stores SUM(TRANSPOSE(...)); value class would be read as SUM(@TRANSPOSE(...)).
        if (cls == ClassRef)
            return info.ReturnClass switch { 'R' => ClassRef, 'A' => ClassArray, _ => ClassValue };
        return cls;
    }

    private void EmitArgument(XlsbExpr argument, XlsbFunctionInfo info, int index, bool forceArray)
    {
        var parameterClass = info.ParameterClass(index);
        switch (parameterClass)
        {
            case 'R':
                Emit(argument, forceArray ? ClassArray : ClassRef, forceArray);
                break;
            case 'A':
                Emit(argument, ClassArray, forceArray: true);
                break;
            default:
                Emit(argument, OperandClass(forceArray), forceArray);
                break;
        }
    }

    private void EmitFunctionToken(XlsbFunctionInfo info, int argumentCount, byte resultClass)
    {
        if (info.IsFixedArity)
            _tokens.U8(0x01 | resultClass).U16(info.Index);
        else
            _tokens.U8(0x02 | resultClass).U8(argumentCount).U16(info.Index);
    }

    // IF(c, t[, f]):  c  tAttrIf(→f)  t  tAttrSkip(→end)  [f  tAttrSkip(→end)]  tFuncVar(IF)
    private void EmitIf(IReadOnlyList<XlsbExpr> args, XlsbFunctionInfo info, byte resultClass, bool forceArray)
    {
        EmitArgument(args[0], info, 0, forceArray);
        var ifOffset = _tokens.Length;
        _tokens.U8(0x19).U8(0x02).U16(0);
        EmitArgument(args[1], info, 1, forceArray);
        var skipAfterTrue = _tokens.Length;
        _tokens.U8(0x19).U8(0x08).U16(0);
        // tAttrIf jumps over the true branch and its tAttrSkip.
        PatchU16(ifOffset + 2, _tokens.Length - (ifOffset + 4));

        int? skipAfterFalse = null;
        if (args.Count > 2)
        {
            EmitArgument(args[2], info, 2, forceArray);
            skipAfterFalse = _tokens.Length;
            _tokens.U8(0x19).U8(0x08).U16(0);
        }

        var funcOffset = _tokens.Length;
        EmitFunctionToken(info, args.Count, resultClass);
        // tAttrSkip counts bytes to skip minus one, landing on the last byte before the function token.
        PatchU16(skipAfterTrue + 2, funcOffset - (skipAfterTrue + 4) + 3);
        if (skipAfterFalse is { } offset)
            PatchU16(offset + 2, funcOffset - (offset + 4) + 3);
    }

    // CHOOSE(i, v1, ..., vn): i  tAttrChoose(n, offsets)  v1 tAttrSkip ... vn tAttrSkip  tFuncVar(CHOOSE)
    private void EmitChoose(IReadOnlyList<XlsbExpr> args, XlsbFunctionInfo info, byte resultClass, bool forceArray)
    {
        EmitArgument(args[0], info, 0, forceArray);
        var choices = args.Count - 1;
        var chooseOffset = _tokens.Length;
        _tokens.U8(0x19).U8(0x04).U16(choices).Zeros(2 * (choices + 1));
        var jumpBase = _tokens.Length - 2 * (choices + 1); // offsets are relative to the jump table start
        var offsets = new int[choices + 1];
        var skips = new int[choices];
        for (var i = 0; i < choices; i++)
        {
            offsets[i] = _tokens.Length - jumpBase;
            EmitArgument(args[i + 1], info, i + 1, forceArray);
            skips[i] = _tokens.Length;
            _tokens.U8(0x19).U8(0x08).U16(0);
        }
        offsets[choices] = _tokens.Length - jumpBase;
        var funcOffset = _tokens.Length;
        EmitFunctionToken(info, args.Count, resultClass);

        for (var i = 0; i <= choices; i++)
            PatchU16(chooseOffset + 4 + 2 * i, offsets[i]);
        foreach (var skip in skips)
            PatchU16(skip + 2, funcOffset - (skip + 4) + 3);
    }

    // PtgArray: the token carries 14 unused bytes; rows, columns and values go to the extra data.
    private void EmitArray(XlsbArrayExpr array, byte cls)
    {
        _tokens.U8(0x00 | cls).Zeros(14);
        var rows = array.Rows.Count;
        var columns = array.Rows[0].Count;
        _extra.I32(rows).I32(columns);
        foreach (var row in array.Rows)
        {
            foreach (var item in row)
            {
                switch (item)
                {
                    case XlsbNumberExpr number:
                        _extra.U8(0x00).F64(number.Value);
                        break;
                    case XlsbStringExpr text:
                        _extra.U8(0x01).ShortString(text.Value);
                        break;
                    case XlsbBoolExpr boolean:
                        _extra.U8(0x02).U8(boolean.Value ? 1 : 0);
                        break;
                    case XlsbErrorExpr error:
                        _extra.U8(0x04).U8(error.Code).Zeros(3);
                        break;
                    default:
                        throw new XlsbFormulaException("Unsupported value in array constant.");
                }
            }
        }
    }
}
