using System.Globalization;
using System.Text;

namespace FreeX.Core.IO.Xlsb;

/// <summary>The formula could not be turned into BIFF12 tokens (or back).</summary>
internal sealed class XlsbFormulaException : Exception
{
    public XlsbFormulaException(string message) : base(message)
    {
    }
}

// Syntax tree for formula text as Excel stores it in OOXML (English function names, comma
// separators, A1 references). Kept separate from FreeX's evaluation parser because the binary
// encoding has to keep everything the text says: parentheses, unions, ranges between arbitrary
// reference expressions, sheet spans and undefined names.
internal abstract record XlsbExpr;

internal sealed record XlsbNumberExpr(double Value) : XlsbExpr;

internal sealed record XlsbStringExpr(string Value) : XlsbExpr;

internal sealed record XlsbBoolExpr(bool Value) : XlsbExpr;

internal sealed record XlsbErrorExpr(byte Code) : XlsbExpr;

internal sealed record XlsbMissingExpr : XlsbExpr;

internal sealed record XlsbArrayExpr(IReadOnlyList<IReadOnlyList<XlsbExpr>> Rows) : XlsbExpr;

/// <summary>A sheet prefix: one sheet ("Sheet1!") or a span ("Sheet1:Sheet3!").</summary>
internal sealed record XlsbSheetSpec(string FirstSheet, string? LastSheet)
{
    /// <summary>The linked workbook's formula number ([1]Sheet1!A1); 0 for this workbook. A name of the
    /// linked workbook itself ([1]!Total) has an empty <see cref="FirstSheet"/>.</summary>
    public int Book { get; init; }
}

/// <summary>One end of a reference. Row or column is null for whole-column / whole-row references.</summary>
internal readonly record struct XlsbRefPoint(int Row, int Column, bool RowAbsolute, bool ColumnAbsolute);

internal sealed record XlsbCellRefExpr(XlsbSheetSpec? Sheet, XlsbRefPoint Point) : XlsbExpr;

internal sealed record XlsbAreaRefExpr(XlsbSheetSpec? Sheet, XlsbRefPoint First, XlsbRefPoint Last) : XlsbExpr;

/// <summary>#REF! written with a sheet prefix, e.g. Sheet1!#REF!.</summary>
internal sealed record XlsbRefErrorExpr(XlsbSheetSpec Sheet) : XlsbExpr;

internal sealed record XlsbNameExpr(XlsbSheetSpec? Sheet, string Name) : XlsbExpr;

internal sealed record XlsbStructuredRefExpr(string TableName, string Specifier) : XlsbExpr;

internal sealed record XlsbFunctionExpr(string Name, IReadOnlyList<XlsbExpr> Arguments) : XlsbExpr
{
    /// <summary>The linked workbook or add-in that defines the function ([1]!Func(1)); null otherwise.</summary>
    public XlsbSheetSpec? Linked { get; init; }
}

/// <summary>A call of the function another call returns: LAMBDA(x,x*2)(3).</summary>
internal sealed record XlsbCallExpr(XlsbExpr Callee, IReadOnlyList<XlsbExpr> Arguments) : XlsbExpr;

internal enum XlsbBinaryOperator
{
    Add = 0x03, Subtract = 0x04, Multiply = 0x05, Divide = 0x06, Power = 0x07, Concat = 0x08,
    Less = 0x09, LessEqual = 0x0A, Equal = 0x0B, GreaterEqual = 0x0C, Greater = 0x0D, NotEqual = 0x0E,
    Intersect = 0x0F, Union = 0x10, Range = 0x11,
}

internal sealed record XlsbBinaryExpr(XlsbBinaryOperator Operator, XlsbExpr Left, XlsbExpr Right) : XlsbExpr;

internal enum XlsbUnaryOperator { Plus = 0x12, Minus = 0x13, Percent = 0x14 }

internal sealed record XlsbUnaryExpr(XlsbUnaryOperator Operator, XlsbExpr Operand) : XlsbExpr;

internal sealed record XlsbParenExpr(XlsbExpr Inner) : XlsbExpr;

internal static class XlsbErrorCodes
{
    private static readonly (string Text, byte Code)[] Codes =
    [
        ("#NULL!", 0x00), ("#DIV/0!", 0x07), ("#VALUE!", 0x0F), ("#REF!", 0x17),
        ("#NAME?", 0x1D), ("#NUM!", 0x24), ("#N/A", 0x2A), ("#GETTING_DATA", 0x2B),
    ];

    public static bool TryGetCode(string text, out byte code)
    {
        foreach (var entry in Codes)
        {
            if (string.Equals(entry.Text, text, StringComparison.OrdinalIgnoreCase))
            {
                code = entry.Code;
                return true;
            }
        }
        code = 0;
        return false;
    }

    public static string? GetText(byte code)
    {
        foreach (var entry in Codes)
        {
            if (entry.Code == code)
                return entry.Text;
        }
        return null;
    }

    /// <summary>Every error literal Excel knows, longest first so prefixes do not win.</summary>
    public static readonly string[] AllLiterals =
    [
        "#GETTING_DATA", "#DIV/0!", "#VALUE!", "#NAME?", "#SPILL!", "#CALC!", "#FIELD!", "#BLOCKED!",
        "#CONNECT!", "#UNKNOWN!", "#PYTHON!", "#BUSY!", "#NULL!", "#REF!", "#NUM!", "#N/A",
    ];
}

/// <summary>Parses OOXML formula text into <see cref="XlsbExpr"/>.</summary>
internal sealed class XlsbFormulaTextParser
{
    private readonly string _text;
    private int _pos;

    private XlsbFormulaTextParser(string text)
    {
        _text = text;
    }

    public static XlsbExpr Parse(string text)
    {
        var body = text.Trim();
        if (body.StartsWith('='))
            body = body[1..];
        if (body.Length == 0)
            throw new XlsbFormulaException("Empty formula.");

        var parser = new XlsbFormulaTextParser(body);
        var expr = parser.ParseExpression(allowUnion: true);
        parser.SkipSpaces();
        if (parser._pos < parser._text.Length)
            throw new XlsbFormulaException($"Unexpected '{parser._text[parser._pos]}' in formula.");
        return expr;
    }

    private char Peek(int offset = 0) => _pos + offset < _text.Length ? _text[_pos + offset] : '\0';

    private void SkipSpaces()
    {
        while (_pos < _text.Length && IsSpace(_text[_pos]))
            _pos++;
    }

    private static bool IsSpace(char ch) => ch is ' ' or '\n' or '\r' or '\t';

    // expr := comparison ; a top-level comma is a union only where allowed.
    private XlsbExpr ParseExpression(bool allowUnion)
    {
        var left = ParseComparison();
        if (!allowUnion)
            return left;
        SkipSpaces();
        while (Peek() == ',')
        {
            _pos++;
            var right = ParseComparison();
            left = new XlsbBinaryExpr(XlsbBinaryOperator.Union, left, right);
            SkipSpaces();
        }
        return left;
    }

    private XlsbExpr ParseComparison()
    {
        var left = ParseConcat();
        while (true)
        {
            SkipSpaces();
            XlsbBinaryOperator op;
            if (Peek() == '<' && Peek(1) == '=') { op = XlsbBinaryOperator.LessEqual; _pos += 2; }
            else if (Peek() == '>' && Peek(1) == '=') { op = XlsbBinaryOperator.GreaterEqual; _pos += 2; }
            else if (Peek() == '<' && Peek(1) == '>') { op = XlsbBinaryOperator.NotEqual; _pos += 2; }
            else if (Peek() == '<') { op = XlsbBinaryOperator.Less; _pos++; }
            else if (Peek() == '>') { op = XlsbBinaryOperator.Greater; _pos++; }
            else if (Peek() == '=') { op = XlsbBinaryOperator.Equal; _pos++; }
            else return left;
            left = new XlsbBinaryExpr(op, left, ParseConcat());
        }
    }

    private XlsbExpr ParseConcat()
    {
        var left = ParseAdditive();
        while (true)
        {
            SkipSpaces();
            if (Peek() != '&')
                return left;
            _pos++;
            left = new XlsbBinaryExpr(XlsbBinaryOperator.Concat, left, ParseAdditive());
        }
    }

    private XlsbExpr ParseAdditive()
    {
        var left = ParseMultiplicative();
        while (true)
        {
            SkipSpaces();
            var ch = Peek();
            if (ch != '+' && ch != '-')
                return left;
            _pos++;
            var op = ch == '+' ? XlsbBinaryOperator.Add : XlsbBinaryOperator.Subtract;
            left = new XlsbBinaryExpr(op, left, ParseMultiplicative());
        }
    }

    private XlsbExpr ParseMultiplicative()
    {
        var left = ParsePower();
        while (true)
        {
            SkipSpaces();
            var ch = Peek();
            if (ch != '*' && ch != '/')
                return left;
            _pos++;
            var op = ch == '*' ? XlsbBinaryOperator.Multiply : XlsbBinaryOperator.Divide;
            left = new XlsbBinaryExpr(op, left, ParsePower());
        }
    }

    private XlsbExpr ParsePower()
    {
        var left = ParsePercent();
        while (true)
        {
            SkipSpaces();
            if (Peek() != '^')
                return left;
            _pos++;
            left = new XlsbBinaryExpr(XlsbBinaryOperator.Power, left, ParsePercent());
        }
    }

    private XlsbExpr ParsePercent()
    {
        var operand = ParseUnary();
        while (true)
        {
            SkipSpaces();
            if (Peek() != '%')
                return operand;
            _pos++;
            operand = new XlsbUnaryExpr(XlsbUnaryOperator.Percent, operand);
        }
    }

    private XlsbExpr ParseUnary()
    {
        SkipSpaces();
        var ch = Peek();
        if (ch == '-')
        {
            _pos++;
            return new XlsbUnaryExpr(XlsbUnaryOperator.Minus, ParseUnary());
        }
        if (ch == '+')
        {
            _pos++;
            return new XlsbUnaryExpr(XlsbUnaryOperator.Plus, ParseUnary());
        }
        if (ch == '@')
        {
            // Implicit intersection; OOXML stores it as _xlfn.SINGLE().
            _pos++;
            return new XlsbFunctionExpr("_xlfn.SINGLE", [ParseUnary()]);
        }
        return ParseIntersection();
    }

    // Intersection is a space between two reference operands.
    private XlsbExpr ParseIntersection()
    {
        var left = ParseRange();
        while (true)
        {
            var save = _pos;
            var sawSpace = false;
            while (_pos < _text.Length && IsSpace(_text[_pos]))
            {
                _pos++;
                sawSpace = true;
            }
            if (!sawSpace || !StartsOperand(Peek()))
            {
                _pos = save;
                return left;
            }
            left = new XlsbBinaryExpr(XlsbBinaryOperator.Intersect, left, ParseRange());
        }
    }

    private static bool StartsOperand(char ch) =>
        char.IsLetter(ch) || ch is '$' or '\'' or '(' or '_' or '\\' or '[' || char.IsDigit(ch);

    private XlsbExpr ParseRange()
    {
        var left = ParsePrimary();
        while (Peek() == ':')
        {
            _pos++;
            left = new XlsbBinaryExpr(XlsbBinaryOperator.Range, left, ParsePrimary());
        }
        return left;
    }

    private XlsbExpr ParsePrimary()
    {
        SkipSpaces();
        var ch = Peek();
        if (ch == '\0')
            throw new XlsbFormulaException("Formula ends unexpectedly.");

        if (ch == '(')
        {
            _pos++;
            var inner = ParseExpression(allowUnion: true);
            SkipSpaces();
            Expect(')');
            return new XlsbParenExpr(inner);
        }

        if (ch == '"')
            return new XlsbStringExpr(ReadStringLiteral());

        if (ch == '{')
            return ParseArray();

        if (ch == '#')
        {
            var code = ReadErrorLiteral();
            return new XlsbErrorExpr(code);
        }

        if (char.IsDigit(ch) || (ch == '.' && char.IsDigit(Peek(1))))
        {
            // "1:3" is a whole-row reference, not a number.
            if (TryReadRowRange(null, out var rowRange))
                return rowRange;
            return new XlsbNumberExpr(ReadNumber());
        }

        if (ch == '[')
        {
            // A linked workbook: [1]Sheet1!A1, [1]Jan:Mar!A1 or [1]!Total.
            var book = ReadBookNumber();
            if (Peek() == '!')
            {
                _pos++;
                return ParseQualified(new XlsbSheetSpec(string.Empty, null) { Book = book });
            }

            var first = ReadWhile(IsNameChar);
            string? last = null;
            if (Peek() == ':')
            {
                _pos++;
                last = ReadWhile(IsNameChar);
            }

            if (first.Length == 0 || last is { Length: 0 })
                throw new XlsbFormulaException("Expected a sheet name after the linked workbook's number.");
            Expect('!');
            return ParseQualified(new XlsbSheetSpec(first, last) { Book = book });
        }

        // Quoted sheet name.
        if (ch == '\'')
        {
            var sheet = ReadSheetPrefix();
            return ParseQualified(sheet);
        }

        return ParseIdentifierOperand();
    }

    private void Expect(char ch)
    {
        if (Peek() != ch)
            throw new XlsbFormulaException($"Expected '{ch}' in formula.");
        _pos++;
    }

    private string ReadStringLiteral()
    {
        _pos++; // opening quote
        var builder = new StringBuilder();
        while (true)
        {
            if (_pos >= _text.Length)
                throw new XlsbFormulaException("Unterminated string in formula.");
            var c = _text[_pos++];
            if (c == '"')
            {
                if (Peek() == '"')
                {
                    builder.Append('"');
                    _pos++;
                    continue;
                }
                return builder.ToString();
            }
            builder.Append(c);
        }
    }

    private byte ReadErrorLiteral()
    {
        foreach (var literal in XlsbErrorCodes.AllLiterals)
        {
            if (string.Compare(_text, _pos, literal, 0, literal.Length, StringComparison.OrdinalIgnoreCase) == 0)
            {
                _pos += literal.Length;
                if (!XlsbErrorCodes.TryGetCode(literal, out var code))
                    throw new XlsbFormulaException($"The error value {literal} cannot be stored in an .xlsb formula.");
                return code;
            }
        }
        throw new XlsbFormulaException("Unknown error literal in formula.");
    }

    private double ReadNumber()
    {
        var start = _pos;
        while (char.IsDigit(Peek())) _pos++;
        if (Peek() == '.')
        {
            _pos++;
            while (char.IsDigit(Peek())) _pos++;
        }
        if (Peek() is 'e' or 'E' && (char.IsDigit(Peek(1)) || (Peek(1) is '+' or '-' && char.IsDigit(Peek(2)))))
        {
            _pos += 2;
            while (char.IsDigit(Peek())) _pos++;
        }
        var token = _text[start.._pos];
        if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            throw new XlsbFormulaException($"Invalid number '{token}' in formula.");
        return value;
    }

    private XlsbExpr ParseArray()
    {
        _pos++; // {
        var rows = new List<IReadOnlyList<XlsbExpr>>();
        var row = new List<XlsbExpr>();
        while (true)
        {
            SkipSpaces();
            row.Add(ParseArrayItem());
            SkipSpaces();
            var c = Peek();
            _pos++;
            if (c == ',')
                continue;
            if (c == ';')
            {
                rows.Add(row);
                row = [];
                continue;
            }
            if (c == '}')
            {
                rows.Add(row);
                break;
            }
            throw new XlsbFormulaException("Malformed array constant in formula.");
        }

        if (rows.Any(r => r.Count != rows[0].Count))
            throw new XlsbFormulaException("Array constant rows have different lengths.");
        return new XlsbArrayExpr(rows);
    }

    private XlsbExpr ParseArrayItem()
    {
        var c = Peek();
        if (c == '"')
            return new XlsbStringExpr(ReadStringLiteral());
        if (c == '#')
            return new XlsbErrorExpr(ReadErrorLiteral());
        var negative = false;
        if (c is '-' or '+')
        {
            negative = c == '-';
            _pos++;
            SkipSpaces();
        }
        if (char.IsDigit(Peek()) || Peek() == '.')
        {
            var value = ReadNumber();
            return new XlsbNumberExpr(negative ? -value : value);
        }
        var word = ReadWhile(char.IsLetter);
        if (word.Equals("TRUE", StringComparison.OrdinalIgnoreCase))
            return new XlsbBoolExpr(true);
        if (word.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
            return new XlsbBoolExpr(false);
        throw new XlsbFormulaException("Unsupported value in array constant.");
    }

    private string ReadWhile(Func<char, bool> predicate)
    {
        var start = _pos;
        while (_pos < _text.Length && predicate(_text[_pos]))
            _pos++;
        return _text[start.._pos];
    }

    // [1]: the number a linked workbook goes by in a formula.
    private int ReadBookNumber()
    {
        _pos++;
        var digits = ReadWhile(char.IsAsciiDigit);
        if (digits.Length == 0 || Peek() != ']' ||
            !int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var book) || book < 1)
        {
            throw new XlsbFormulaException("External workbook references are written by number in .xlsb formulas.");
        }

        _pos++;
        return book;
    }

    private static bool IsNameChar(char ch) =>
        char.IsLetterOrDigit(ch) || ch is '_' or '.' or '\\' or '?' or '$' || ch > 127;

    private XlsbSheetSpec ReadSheetPrefix()
    {
        // 'Sheet name'! or 'First:Last'!
        _pos++; // opening quote
        var builder = new StringBuilder();
        while (true)
        {
            if (_pos >= _text.Length)
                throw new XlsbFormulaException("Unterminated sheet name in formula.");
            var c = _text[_pos++];
            if (c == '\'')
            {
                if (Peek() == '\'')
                {
                    builder.Append('\'');
                    _pos++;
                    continue;
                }
                break;
            }
            builder.Append(c);
        }
        Expect('!');
        var name = builder.ToString();
        var book = 0;
        if (name.StartsWith('['))
        {
            // '[1]My Sheet'!A1: a sheet of a linked workbook.
            var end = name.IndexOf(']');
            if (end < 2 || !int.TryParse(name.AsSpan(1, end - 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out book) || book < 1)
                throw new XlsbFormulaException("External workbook references are written by number in .xlsb formulas.");
            name = name[(end + 1)..];
            if (name.Length == 0)
                return new XlsbSheetSpec(string.Empty, null) { Book = book };
        }
        var colon = name.IndexOf(':');
        return colon > 0
            ? new XlsbSheetSpec(name[..colon], name[(colon + 1)..]) { Book = book }
            : new XlsbSheetSpec(name, null) { Book = book };
    }

    private XlsbExpr ParseIdentifierOperand()
    {
        var start = _pos;
        var word = ReadWhile(IsNameChar);
        if (word.Length == 0)
            throw new XlsbFormulaException($"Unexpected '{Peek()}' in formula.");

        // Sheet prefix: Sheet1!A1 or Sheet1:Sheet3!A1
        if (Peek() == '!')
        {
            _pos++;
            return ParseQualified(new XlsbSheetSpec(word, null));
        }
        if (Peek() == ':' && !LooksLikeReference(word))
        {
            var save = _pos;
            _pos++;
            var second = ReadWhile(IsNameChar);
            if (second.Length > 0 && Peek() == '!')
            {
                _pos++;
                return ParseQualified(new XlsbSheetSpec(word, second));
            }
            _pos = save;
        }

        // Function call
        if (Peek() == '(')
        {
            _pos++;
            XlsbExpr call = new XlsbFunctionExpr(word, ParseArguments());
            // LAMBDA(x,x*2)(3) calls the function the first call returns.
            while (Peek() == '(')
            {
                _pos++;
                call = new XlsbCallExpr(call, ParseArguments());
            }
            return call;
        }

        // Structured reference: Table1[Column] / Table1[[#This Row],[Column]]
        if (Peek() == '[')
        {
            var specStart = _pos;
            var depth = 0;
            while (_pos < _text.Length)
            {
                var c = _text[_pos++];
                if (c == '\'' && _pos < _text.Length)
                {
                    _pos++; // escaped character
                    continue;
                }
                if (c == '[') depth++;
                else if (c == ']' && --depth == 0) break;
            }
            if (depth != 0)
                throw new XlsbFormulaException("Unterminated structured reference.");
            return new XlsbStructuredRefExpr(word, _text[specStart.._pos]);
        }

        _pos = start;
        if (TryReadReference(null, out var reference))
            return reference;
        _pos = start + word.Length;

        if (word.Equals("TRUE", StringComparison.OrdinalIgnoreCase))
            return new XlsbBoolExpr(true);
        if (word.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
            return new XlsbBoolExpr(false);

        return new XlsbNameExpr(null, word);
    }

    private XlsbExpr ParseQualified(XlsbSheetSpec sheet)
    {
        if (Peek() == '#')
        {
            var code = ReadErrorLiteral();
            if (code != 0x17)
                throw new XlsbFormulaException("Unexpected error value after a sheet name.");
            return new XlsbRefErrorExpr(sheet);
        }

        var start = _pos;
        if (TryReadRowRange(sheet, out var rows))
            return rows;
        if (TryReadReference(sheet, out var reference))
            return reference;
        _pos = start;
        var name = ReadWhile(IsNameChar);
        if (name.Length == 0)
            throw new XlsbFormulaException("Expected a reference after the sheet name.");
        if (sheet.LastSheet is not null)
            throw new XlsbFormulaException("A sheet span cannot qualify a name.");
        if (sheet.Book > 0 && Peek() == '(')
        {
            // A function of a linked workbook or an add-in: [1]!Func(1).
            _pos++;
            return new XlsbFunctionExpr(name, ParseArguments()) { Linked = sheet };
        }
        return new XlsbNameExpr(sheet, name);
    }

    private static bool LooksLikeReference(string word)
    {
        var i = 0;
        if (i < word.Length && word[i] == '$') i++;
        var letters = 0;
        while (i < word.Length && char.IsAsciiLetter(word[i])) { i++; letters++; }
        if (i < word.Length && word[i] == '$') i++;
        var digits = 0;
        while (i < word.Length && char.IsAsciiDigit(word[i])) { i++; digits++; }
        return i == word.Length && letters is >= 0 and <= 3 && (letters > 0 || digits > 0);
    }

    private List<XlsbExpr> ParseArguments()
    {
        var args = new List<XlsbExpr>();
        SkipSpaces();
        if (Peek() == ')')
        {
            _pos++;
            return args;
        }
        while (true)
        {
            SkipSpaces();
            if (Peek() is ',' or ')')
                args.Add(new XlsbMissingExpr());
            else
                args.Add(ParseExpression(allowUnion: false));
            SkipSpaces();
            var c = Peek();
            _pos++;
            if (c == ',')
                continue;
            if (c == ')')
                return args;
            throw new XlsbFormulaException("Expected ',' or ')' in function arguments.");
        }
    }

    // Reads A1, $A$1, A1:B2, A:B, or (after a sheet prefix) the same. Leaves _pos unchanged on failure.
    private bool TryReadReference(XlsbSheetSpec? sheet, out XlsbExpr reference)
    {
        reference = null!;
        var start = _pos;
        if (!TryReadPoint(out var first, out var hasRow, out var hasColumn) || IsNameChar(Peek()) || Peek() == '(')
        {
            _pos = start;
            return false;
        }

        if (hasRow && hasColumn)
        {
            if (Peek() == ':')
            {
                var save = _pos;
                _pos++;
                if (TryReadPoint(out var last, out var lastRow, out var lastColumn) && lastRow && lastColumn &&
                    !IsNameChar(Peek()) && Peek() != '(' && Peek() != '!')
                {
                    reference = new XlsbAreaRefExpr(sheet, first, last);
                    return true;
                }
                _pos = save;
            }
            reference = new XlsbCellRefExpr(sheet, first);
            return true;
        }

        if (hasColumn && Peek() == ':')
        {
            _pos++;
            if (TryReadPoint(out var last, out var lastRow, out var lastColumn) && !lastRow && lastColumn &&
                !IsNameChar(Peek()) && Peek() != '(')
            {
                reference = new XlsbAreaRefExpr(
                    sheet,
                    first with { Row = 0, RowAbsolute = true },
                    last with { Row = XlsbCellRange.MaxRow, RowAbsolute = true });
                return true;
            }
        }

        _pos = start;
        return false;
    }

    private bool TryReadRowRange(XlsbSheetSpec? sheet, out XlsbExpr reference)
    {
        reference = null!;
        var start = _pos;
        if (TryReadPoint(out var first, out var hasRow, out var hasColumn) && hasRow && !hasColumn && Peek() == ':')
        {
            _pos++;
            if (TryReadPoint(out var last, out var lastRow, out var lastColumn) && lastRow && !lastColumn &&
                !IsNameChar(Peek()) && Peek() != '.')
            {
                reference = new XlsbAreaRefExpr(
                    sheet,
                    first with { Column = 0, ColumnAbsolute = true },
                    last with { Column = XlsbCellRange.MaxColumn, ColumnAbsolute = true });
                return true;
            }
        }
        _pos = start;
        return false;
    }

    private bool TryReadPoint(out XlsbRefPoint point, out bool hasRow, out bool hasColumn)
    {
        point = default;
        hasRow = hasColumn = false;
        var start = _pos;

        var columnAbsolute = false;
        if (Peek() == '$')
        {
            columnAbsolute = true;
            _pos++;
        }
        var column = 0;
        var letters = 0;
        while (char.IsAsciiLetter(Peek()))
        {
            column = column * 26 + (char.ToUpperInvariant(Peek()) - 'A' + 1);
            letters++;
            _pos++;
        }
        if (letters > 3 || column > XlsbCellRange.MaxColumn + 1)
        {
            _pos = start;
            return false;
        }
        if (letters == 0 && columnAbsolute)
        {
            // "$1" -- absolute row with no column
        }

        var rowAbsolute = false;
        var rowStart = _pos;
        if (Peek() == '$')
        {
            rowAbsolute = true;
            _pos++;
        }
        var row = 0;
        var digits = 0;
        while (char.IsAsciiDigit(Peek()))
        {
            row = row * 10 + (Peek() - '0');
            digits++;
            _pos++;
            if (row > XlsbCellRange.MaxRow + 1)
            {
                _pos = start;
                return false;
            }
        }
        if (digits == 0)
        {
            _pos = rowStart;
            rowAbsolute = false;
        }

        if (letters == 0 && digits == 0)
        {
            _pos = start;
            return false;
        }
        if (letters == 0)
        {
            // Row-only point: the "$" read first belongs to the row.
            rowAbsolute = columnAbsolute || rowAbsolute;
            columnAbsolute = false;
        }
        if (digits > 0 && row == 0)
        {
            _pos = start;
            return false;
        }

        hasColumn = letters > 0;
        hasRow = digits > 0;
        point = new XlsbRefPoint(hasRow ? row - 1 : 0, hasColumn ? column - 1 : 0, rowAbsolute, columnAbsolute);
        return true;
    }
}
