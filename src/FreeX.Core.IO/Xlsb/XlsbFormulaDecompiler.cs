using System.Globalization;
using System.Text;

namespace FreeX.Core.IO.Xlsb;

/// <summary>
/// Turns BIFF12 parsed-formula tokens back into OOXML formula text (the inverse of
/// <see cref="XlsbFormulaCompiler"/>), for opening .xlsb files.
/// </summary>
internal sealed class XlsbFormulaDecompiler
{
    private readonly IXlsbFormulaWorkbook _workbook;
    private readonly XlsbFormulaKind _kind;
    private readonly int _baseRow;
    private readonly int _baseColumn;
    private readonly Stack<string> _stack = new();
    private XlsbPayloadReader _extra = null!;

    private XlsbFormulaDecompiler(IXlsbFormulaWorkbook workbook, XlsbFormulaKind kind, int baseRow, int baseColumn)
    {
        _workbook = workbook;
        _kind = kind;
        _baseRow = baseRow;
        _baseColumn = baseColumn;
    }

    private bool RelativeAsOffset => _kind is XlsbFormulaKind.DataValidation or XlsbFormulaKind.ConditionalFormat or XlsbFormulaKind.Shared;

    /// <summary>Signals a PtgExp token: the cell belongs to a shared or array formula anchored elsewhere.</summary>
    public sealed class SharedFormulaReference(int row, int column) : Exception("PtgExp")
    {
        public int Row { get; } = row;
        public int Column { get; } = column;
    }

    /// <summary>
    /// Decompiles a CellParsedFormula/NameParsedFormula-style block starting at the reader's position:
    /// cce (int32), rgce, cb (int32), rgcb. Returns text without a leading "=".
    /// </summary>
    public static string Decompile(XlsbPayloadReader reader, IXlsbFormulaWorkbook workbook, XlsbFormulaKind kind, int baseRow = 0, int baseColumn = 0)
    {
        var cce = reader.I32();
        if (cce < 0 || cce > reader.Remaining)
            throw new XlsbFormulaException("Invalid formula size.");
        var tokens = reader.Bytes(cce).ToArray();
        var cb = reader.Remaining >= 4 ? reader.I32() : 0;
        if (cb < 0 || cb > reader.Remaining)
            throw new XlsbFormulaException("Invalid formula extra data size.");
        var extra = reader.Bytes(cb).ToArray();
        return Decompile(tokens, extra, workbook, kind, baseRow, baseColumn);
    }

    public static string Decompile(byte[] tokens, byte[] extra, IXlsbFormulaWorkbook workbook, XlsbFormulaKind kind, int baseRow = 0, int baseColumn = 0)
    {
        if (tokens.Length == 0)
            return string.Empty;
        var decompiler = new XlsbFormulaDecompiler(workbook, kind, baseRow, baseColumn);
        decompiler._extra = new XlsbPayloadReader(extra);
        return decompiler.Run(new XlsbPayloadReader(tokens));
    }

    private string Pop()
    {
        if (_stack.Count == 0)
            throw new XlsbFormulaException("Malformed formula token stream.");
        return _stack.Pop();
    }

    private string Run(XlsbPayloadReader reader)
    {
        while (!reader.AtEnd)
        {
            var token = reader.U8();
            var cls = token & 0x60;
            var id = token & 0x1F;
            if (cls == 0)
                ReadBaseToken(reader, token);
            else
                ReadClassifiedToken(reader, id);
        }

        if (_stack.Count != 1)
            throw new XlsbFormulaException("Malformed formula token stream.");
        return _stack.Pop();
    }

    private static readonly string[] BinaryOperators =
    [
        "", "", "", "+", "-", "*", "/", "^", "&", "<", "<=", "=", ">=", ">", "<>", " ", ",", ":",
    ];

    private void ReadBaseToken(XlsbPayloadReader reader, byte token)
    {
        switch (token)
        {
            case 0x01: // PtgExp
            {
                var row = reader.I32();
                var column = _extra.Remaining >= 4 ? _extra.I32() : _baseColumn;
                throw new SharedFormulaReference(row, column);
            }
            case >= 0x03 and <= 0x11:
            {
                var right = Pop();
                var left = Pop();
                _stack.Push(left + BinaryOperators[token] + right);
                break;
            }
            case 0x12:
                _stack.Push("+" + Pop());
                break;
            case 0x13:
                _stack.Push("-" + Pop());
                break;
            case 0x14:
                _stack.Push(Pop() + "%");
                break;
            case 0x15:
                _stack.Push("(" + Pop() + ")");
                break;
            case 0x16:
                _stack.Push(string.Empty);
                break;
            case 0x17:
                _stack.Push(QuoteString(reader.ShortString()));
                break;
            case 0x18:
                ReadExtendedToken(reader);
                break;
            case 0x19:
                ReadAttribute(reader);
                break;
            case 0x1C:
                _stack.Push(XlsbErrorCodes.GetText(reader.U8()) ?? "#N/A");
                break;
            case 0x1D:
                _stack.Push(reader.U8() != 0 ? "TRUE" : "FALSE");
                break;
            case 0x1E:
                _stack.Push(reader.U16().ToString(CultureInfo.InvariantCulture));
                break;
            case 0x1F:
                _stack.Push(FormatNumber(reader.F64()));
                break;
            default:
                throw new XlsbFormulaException($"Unsupported formula token 0x{token:X2}.");
        }
    }

    private void ReadExtendedToken(XlsbPayloadReader reader)
    {
        var type = reader.U8();
        if (type == 0x19)
        {
            reader.Skip(2); // ixti: the table id identifies the table
            var flags = reader.U16();
            var id = reader.I32();
            var firstColumn = reader.U16();
            var lastColumn = reader.U16();
            if ((flags & 0x3000) != 0)
                throw new XlsbFormulaException("References to tables in other workbooks are not supported in .xlsb formulas.");
            var table = _workbook.FindTable(id)
                        ?? throw new XlsbFormulaException("A formula refers to a table the file does not define.");
            _stack.Push(XlsbStructuredReference.FormatList(table,
                new XlsbStructuredReference.ListSelection((flags >> 2) & 0x1F, flags & 0x3, firstColumn, lastColumn)));
            return;
        }
        throw new XlsbFormulaException($"Unsupported extended formula token 0x{type:X2}.");
    }

    private void ReadAttribute(XlsbPayloadReader reader)
    {
        var type = reader.U8();
        switch (type)
        {
            case 0x04: // tAttrChoose
            {
                var count = reader.U16();
                reader.Skip(2 * (count + 1));
                break;
            }
            case 0x10: // tAttrSum
                reader.Skip(2);
                _stack.Push("SUM(" + Pop() + ")");
                break;
            case 0x40:
            case 0x41: // tAttrSpace
                reader.Skip(2);
                break;
            default:
                reader.Skip(2);
                break;
        }
    }

    private void ReadClassifiedToken(XlsbPayloadReader reader, int id)
    {
        switch (id)
        {
            case 0x00: // PtgArray
                reader.Skip(14);
                _stack.Push(ReadArray());
                break;
            case 0x01: // PtgFunc
                PushFunction(reader.U16(), argumentCount: null);
                break;
            case 0x02: // PtgFuncVar
            {
                var count = reader.U8() & 0x7F;
                PushFunction(reader.U16(), count);
                break;
            }
            case 0x03: // PtgName
                _stack.Push(NameText(reader.I32(), null));
                break;
            case 0x04:
                _stack.Push(CellText(reader.I32(), reader.U16(), asOffset: false));
                break;
            case 0x05:
                _stack.Push(AreaText(reader.I32(), reader.I32(), reader.U16(), reader.U16(), asOffset: false));
                break;
            case 0x06: // PtgMemArea: 4 unused + cce; rectangles live in the extra data
                reader.Skip(6);
                SkipMemAreaExtra();
                break;
            case 0x07:
            case 0x08:
                reader.Skip(6);
                break;
            case 0x09:
            case 0x0E:
            case 0x0F:
                reader.Skip(2);
                break;
            case 0x0A:
                reader.Skip(6);
                _stack.Push("#REF!");
                break;
            case 0x0B:
                reader.Skip(12);
                _stack.Push("#REF!");
                break;
            case 0x0C: // PtgRefN
                _stack.Push(CellText(reader.I32(), reader.U16(), asOffset: true));
                break;
            case 0x0D: // PtgAreaN
                _stack.Push(AreaText(reader.I32(), reader.I32(), reader.U16(), reader.U16(), asOffset: true));
                break;
            case 0x19: // PtgNameX
            {
                var ixti = reader.U16();
                var nameIndex = reader.I32();
                if (_workbook.TryGetExternalSheet(ixti, out var book, out _, out _))
                {
                    _stack.Push(ExternalNameText(book, nameIndex));
                    break;
                }
                // A name in another workbook or an add-in (=SomeAddin.xlam!Func(1)): its index counts
                // that workbook's names, not this one's, so it must not be read as one of ours.
                if (_workbook.IsOtherWorkbook(ixti))
                    throw new XlsbFormulaException("The formula uses a name in another workbook or an add-in, which FreeX cannot open from .xlsb yet.");
                string? sheetPrefix = null;
                if (_workbook.TryGetExternSheet(ixti, out var first, out var last) && first >= 0 && first == last)
                    sheetPrefix = SheetPrefix(first, last);
                _stack.Push(NameText(nameIndex, sheetPrefix));
                break;
            }
            // A reference into a deleted sheet is #REF!, as Excel shows it in an .xlsx file.
            case 0x1A or 0x1B or 0x1C or 0x1D when _workbook.IsDeletedSheet(reader.PeekU16()):
                reader.Skip(2 + (id is 0x1A or 0x1C ? 6 : 12));
                _stack.Push("#REF!");
                break;
            case 0x1A: // PtgRef3d
            {
                var prefix = ExternPrefix(reader.U16());
                _stack.Push(prefix + CellText(reader.I32(), reader.U16(), RelativeAsOffset));
                break;
            }
            case 0x1B: // PtgArea3d
            {
                var prefix = ExternPrefix(reader.U16());
                _stack.Push(prefix + AreaText(reader.I32(), reader.I32(), reader.U16(), reader.U16(), RelativeAsOffset));
                break;
            }
            case 0x1C: // PtgRefErr3d
            {
                var prefix = ExternPrefix(reader.U16());
                reader.Skip(6);
                _stack.Push(prefix + "#REF!");
                break;
            }
            case 0x1D: // PtgAreaErr3d
            {
                var prefix = ExternPrefix(reader.U16());
                reader.Skip(12);
                _stack.Push(prefix + "#REF!");
                break;
            }
            default:
                throw new XlsbFormulaException($"Unsupported formula token class 0x{id:X2}.");
        }
    }

    private void SkipMemAreaExtra()
    {
        if (_extra.Remaining < 4)
            return;
        var count = _extra.I32();
        _extra.Skip(Math.Min(_extra.Remaining, 16 * Math.Max(0, count)));
    }

    private string ReadArray()
    {
        var rows = _extra.I32();
        var columns = _extra.I32();
        if (rows <= 0 || columns <= 0)
            throw new XlsbFormulaException("Empty array constant.");
        var builder = new StringBuilder("{");
        for (var r = 0; r < rows; r++)
        {
            if (r > 0)
                builder.Append(';');
            for (var c = 0; c < columns; c++)
            {
                if (c > 0)
                    builder.Append(',');
                var type = _extra.U8();
                switch (type)
                {
                    case 0x00:
                        builder.Append(FormatNumber(_extra.F64()));
                        break;
                    case 0x01:
                        builder.Append(QuoteString(_extra.ShortString()));
                        break;
                    case 0x02:
                        builder.Append(_extra.U8() != 0 ? "TRUE" : "FALSE");
                        break;
                    case 0x04:
                        builder.Append(XlsbErrorCodes.GetText(_extra.U8()) ?? "#N/A");
                        _extra.Skip(3);
                        break;
                    default:
                        throw new XlsbFormulaException("Unsupported array constant value.");
                }
            }
        }
        return builder.Append('}').ToString();
    }

    // index is the token's whole field: a command equivalent of a macro sheet (SELECT, FORMULA)
    // has the fCeFunc bit (0x8000) set, and is not the built-in function of the index below it.
    private void PushFunction(int index, int? argumentCount)
    {
        if (index == XlsbFunctionTable.NamedCallIndex)
        {
            var count = argumentCount ?? 1;
            var args = PopArguments(count - 1);
            var name = Pop();
            _stack.Push(name + "(" + string.Join(',', args) + ")");
            return;
        }

        if (!((index & 0x8000) == 0 && XlsbFunctionTable.TryGetByIndex(index, out var info)) &&
            !XlsbMacroFunctionTable.TryGetByIndex(index, out info))
            throw new XlsbFormulaException($"Unknown function index {index}.");
        var arguments = PopArguments(argumentCount ?? info.MinArguments);
        _stack.Push(info.Name + "(" + string.Join(',', arguments) + ")");
    }

    private string[] PopArguments(int count)
    {
        if (count < 0 || count > _stack.Count)
            throw new XlsbFormulaException("Malformed function call in formula.");
        var args = new string[count];
        for (var i = count - 1; i >= 0; i--)
            args[i] = Pop();
        return args;
    }

    private string NameText(int nameIndex, string? sheetPrefix)
    {
        if (!_workbook.TryGetName(nameIndex, out var name, out _, out _))
            return "#NAME?";
        // A LET/LAMBDA parameter is a hidden "_xlpm." name, and keeps that prefix, as SpreadsheetML
        // writes it: Excel refuses an .xlsx whose LET names a bare parameter. The .xlsx loader
        // shows it bare.
        return sheetPrefix + name;
    }

    // A name of a linked workbook: [1]!Total, or [1]Data2!Local for one local to a sheet.
    private static string ExternalNameText(XlsbExternalBook book, int nameIndex)
    {
        if (nameIndex < 1 || nameIndex > book.Names.Count)
            throw new XlsbFormulaException("A formula refers to a name the linked workbook does not define.");
        var name = book.Names[nameIndex - 1];
        var prefix = "[" + book.Number.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";
        return name.SheetIndex >= 0
            ? ExternalSheetPrefix(prefix, book.SheetName(name.SheetIndex)) + name.Name
            : prefix + "!" + name.Name;
    }

    // [1]Data!, [1]Data:Data2! or '[1]My Data'!, as .xlsx writes a reference to a linked workbook.
    private static string ExternalSheetPrefix(string book, string sheets, bool singleSheet = true)
    {
        var quoted = QuoteSheetName(sheets, singleSheet);
        return quoted.StartsWith('\'')
            ? "'" + book + quoted[1..] + "!"
            : book + quoted + "!";
    }

    private string ExternPrefix(int ixti)
    {
        if (_workbook.TryGetExternalSheet(ixti, out var book, out var firstSheet, out var lastSheet))
        {
            if (firstSheet < 0 || lastSheet < 0)
                throw new XlsbFormulaException("A formula refers to a linked workbook without naming one of its sheets.");
            var sheets = firstSheet == lastSheet
                ? book.SheetName(firstSheet)
                : book.SheetName(firstSheet) + ":" + book.SheetName(lastSheet);
            return ExternalSheetPrefix("[" + book.Number.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]", sheets, firstSheet == lastSheet);
        }

        if (!_workbook.TryGetExternSheet(ixti, out var first, out var last))
            throw new XlsbFormulaException("The formula refers to another workbook, which FreeX cannot open from .xlsb yet.");
        return SheetPrefix(first, last);
    }

    private string SheetPrefix(int first, int last)
    {
        var text = first == last
            ? _workbook.GetSheetName(first)
            : _workbook.GetSheetName(first) + ":" + _workbook.GetSheetName(last);
        return QuoteSheetName(text, first == last) + "!";
    }

    internal static string QuoteSheetName(string name, bool singleSheet = true)
    {
        var needsQuotes = name.Length == 0 || char.IsDigit(name[0]) || LooksLikeCellReference(name) ||
                          name.Any(ch => !(char.IsLetterOrDigit(ch) || ch == '_' || ch == '.' || (!singleSheet && ch == ':')));
        return needsQuotes ? "'" + name.Replace("'", "''", StringComparison.Ordinal) + "'" : name;
    }

    private static bool LooksLikeCellReference(string name)
    {
        if (name.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || name.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
            return true;
        if (XlsbCellRange.TryParse(name, out _) && !name.Contains(':'))
            return true;
        // R1C1-style names (R, C, R1C1, RC2...) are also quoted by Excel.
        return System.Text.RegularExpressions.Regex.IsMatch(name, "^[RrCc]\\d*$|^[Rr]\\d*[Cc]\\d*$");
    }

    private (int Row, int Column, bool RowRelative, bool ColumnRelative) DecodePoint(int row, ushort columnField, bool asOffset)
    {
        var column = columnField & 0x3FFF;
        var columnRelative = (columnField & 0x4000) != 0;
        var rowRelative = (columnField & 0x8000) != 0;
        if (asOffset)
        {
            if (rowRelative)
            {
                row &= 0xFFFFF;
                if (row >= 0x80000)
                    row -= 0x100000;
                row = Wrap(_baseRow + row, XlsbCellRange.MaxRow + 1);
            }
            if (columnRelative)
            {
                if (column >= 0x2000)
                    column -= 0x4000;
                column = Wrap(_baseColumn + column, XlsbCellRange.MaxColumn + 1);
            }
        }
        return (row, column, rowRelative, columnRelative);
    }

    private static int Wrap(int value, int modulus) => ((value % modulus) + modulus) % modulus;

    private string CellText(int row, ushort columnField, bool asOffset)
    {
        var point = DecodePoint(row, columnField, asOffset);
        return PointText(point.Row, point.Column, point.RowRelative, point.ColumnRelative);
    }

    private static string PointText(int row, int column, bool rowRelative, bool columnRelative) =>
        (columnRelative ? "" : "$") + XlsbCellRange.ColumnName(column) +
        (rowRelative ? "" : "$") + (row + 1).ToString(CultureInfo.InvariantCulture);

    private string AreaText(int firstRow, int lastRow, ushort firstColumnField, ushort lastColumnField, bool asOffset)
    {
        var first = DecodePoint(firstRow, firstColumnField, asOffset);
        var last = DecodePoint(lastRow, lastColumnField, asOffset);

        if (first.Row == 0 && last.Row == XlsbCellRange.MaxRow)
        {
            return (first.ColumnRelative ? "" : "$") + XlsbCellRange.ColumnName(first.Column) + ":" +
                   (last.ColumnRelative ? "" : "$") + XlsbCellRange.ColumnName(last.Column);
        }
        if (first.Column == 0 && last.Column == XlsbCellRange.MaxColumn)
        {
            return (first.RowRelative ? "" : "$") + (first.Row + 1).ToString(CultureInfo.InvariantCulture) + ":" +
                   (last.RowRelative ? "" : "$") + (last.Row + 1).ToString(CultureInfo.InvariantCulture);
        }
        return PointText(first.Row, first.Column, first.RowRelative, first.ColumnRelative) + ":" +
               PointText(last.Row, last.Column, last.RowRelative, last.ColumnRelative);
    }

    private static string QuoteString(string value) => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    internal static string FormatNumber(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
