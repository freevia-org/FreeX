using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FreeW.Core.Model;

/// <summary>
/// A table-cell formula field (Word's Table &gt; Data &gt; Formula): a formula expression such as
/// <c>=SUM(ABOVE)</c> plus an optional number-format picture (e.g. <c>#,##0.00</c>). Carried by a
/// <see cref="Run"/> via <see cref="Run.TableFormula"/> and serialised as a <c>w:fldSimple</c> whose
/// <c>w:instr</c> is <c> =SUM(ABOVE) \# "#,##0.00" </c>. The run's <see cref="Run.Text"/> doubles as the
/// cached/last-computed result so field-unaware consumers still render a value.
/// </summary>
public sealed record TableFormulaField(string Expression, string? NumberFormat = null)
{
    /// <summary>
    /// The formula text without the leading <c>=</c> (Word stores the field instruction with the <c>=</c>,
    /// but the bare expression is convenient for evaluation). Empty when the expression is empty.
    /// </summary>
    public string BareExpression =>
        Expression.TrimStart().StartsWith('=') ? Expression.TrimStart()[1..].Trim() : Expression.Trim();
}

/// <summary>
/// Pure evaluator for Word table-cell formulas. Supports aggregates over directional or A1 ranges,
/// A1 cell references, and arithmetic (<c>+ - * / ( )</c>). The result is formatted with an optional number-format
/// picture. Numbers are parsed leniently out of cell text (stripping currency/thousands separators), so a
/// cell containing <c>$1,200.50</c> contributes <c>1200.50</c>, matching Word.
/// </summary>
public static class TableFormulaEvaluator
{
    /// <summary>
    /// Evaluates a literal arithmetic expression outside table context. This is the shared calculation
    /// path for ordinary arithmetic outside a table.
    /// </summary>
    public static string EvaluateLiteralExpression(string expression, string? numberFormat = null)
    {
        try
        {
            return Format(ArithmeticParser.Evaluate(expression.Trim()), numberFormat);
        }
        catch (FormatException)
        {
            return "!Syntax Error";
        }
    }

    /// <summary>
    /// Evaluate <paramref name="formula"/> for the cell at (<paramref name="rowIndex"/>,
    /// <paramref name="columnIndex"/>) of <paramref name="table"/> and format the result. Returns the
    /// formatted result string; on a parse/evaluation error returns Word's literal error marker
    /// <c>!Syntax Error</c> so the field still renders something rather than throwing.
    /// </summary>
    public static string Evaluate(Table table, int rowIndex, int columnIndex, TableFormulaField formula)
    {
        double value;
        try
        {
            value = EvaluateValue(table, rowIndex, columnIndex, formula.BareExpression);
        }
        catch (FormatException)
        {
            return "!Syntax Error";
        }
        return Format(value, formula.NumberFormat);
    }

    internal static bool TryEvaluate(
        Table table, int rowIndex, int columnIndex, TableFormulaField formula, out string result)
    {
        try
        {
            result = Format(EvaluateValue(table, rowIndex, columnIndex, formula.BareExpression), formula.NumberFormat);
            return true;
        }
        catch (FormatException)
        {
            result = string.Empty;
            return false;
        }
    }

    public static bool TryEvaluateDocument(TextDocument document, Table? table, int row, int column,
        TableFormulaField formula, out string result)
    {
        try
        {
            var value = table is null
                ? ArithmeticParser.Evaluate(formula.BareExpression, document: document)
                : new TableEvaluation(table, document).EvaluateFormula(row, column, formula.BareExpression);
            result = Format(value, formula.NumberFormat);
            return true;
        }
        catch (FormatException)
        {
            result = string.Empty;
            return false;
        }
    }

    /// <summary>
    /// Evaluate the bare formula expression (no leading <c>=</c>) to a numeric value. Recognises a single
    /// aggregate function calls, A1 references and arithmetic. Referenced formula cells are evaluated
    /// recursively rather than relying on their cached display text.
    /// Throws <see cref="FormatException"/> on a syntax error.
    /// </summary>
    public static double EvaluateValue(Table table, int rowIndex, int columnIndex, string expression)
    {
        var context = new TableEvaluation(table);
        return context.EvaluateFormula(rowIndex, columnIndex, expression.Trim());
    }

    private static bool TryDirection(string arg, out Direction direction)
    {
        switch (arg)
        {
            case "ABOVE": direction = Direction.Above; return true;
            case "BELOW": direction = Direction.Below; return true;
            case "LEFT": direction = Direction.Left; return true;
            case "RIGHT": direction = Direction.Right; return true;
            default: direction = Direction.Above; return false;
        }
    }

    private enum Direction { Above, Below, Left, Right }

    private sealed class TableEvaluation(Table table, TextDocument? document = null, ParseBudget? budget = null)
    {
        private readonly HashSet<(int Row, int Column)> _active = [];
        private readonly Dictionary<(int Row, int Column), double?> _cache = [];
        private readonly Dictionary<int, IReadOnlyList<TableGridCellProjection>> _rows = [];
        internal readonly ParseBudget Budget = budget ?? new();
        internal Table Table => table;
        internal TextDocument? Document => document;

        private TableGridCellProjection? FindCell(int row, int column)
        {
            if (row < 0 || row >= table.Rows.Count || column < 0)
                return null;
            if (!_rows.TryGetValue(row, out var cells))
                _rows[row] = cells = TableGridProjection.ProjectRow(table.Rows[row]);
            var low = 0;
            var high = cells.Count - 1;
            while (low <= high)
            {
                var middle = low + (high - low) / 2;
                var cell = cells[middle];
                if (column < cell.StartColumn) high = middle - 1;
                else if (column >= cell.EndColumnExclusive) low = middle + 1;
                else return cell;
            }
            return null;
        }

        internal double EvaluateFormula(int row, int column, string expression)
        {
            Budget.Tables.TryAdd(table, this);
            if (FindCell(row, column) is { } origin)
                column = origin.StartColumn;
            var key = (row, column);
            if (!_active.Add(key))
                throw new FormatException("Circular table formula.");
            try
            {
                return ArithmeticParser.Evaluate(expression, this, row, column, Budget);
            }
            finally
            {
                _active.Remove(key);
            }
        }

        internal double? ReadCell(int row, int column)
        {
            if (FindCell(row, column) is not { } projected)
                throw new FormatException("Cell reference outside table.");
            var key = (row, projected.StartColumn);
            if (_active.Contains(key))
                throw new FormatException("Circular table formula.");
            if (_cache.TryGetValue(key, out var cached))
                return cached;
            var cell = projected.Cell;
            var formulas = cell.Paragraphs.SelectMany(p => p.Runs)
                .Where(r => r.TableFormula is not null || r.ComplexField?.Keyword == "=").ToList();
            if (formulas.Count > 1)
                throw new FormatException("Ambiguous formula cell.");
            double? value;
            if (formulas.Count == 1 && formulas[0].ComplexField?.IsLocked != true)
            {
                var formula = formulas[0].TableFormula;
                if (formula is null && formulas[0].ComplexField is { } field)
                    ComplexFieldEngine.TryParseFormula(field, out formula);
                if (formula is null)
                    throw new FormatException("Unsupported formula field.");
                value = EvaluateFormula(row, projected.StartColumn, formula.BareExpression);
            }
            else
                value = TryParseCellNumber(cell.PlainText, out var number) ? number : null;
            _cache[key] = value;
            return value;
        }

        internal IEnumerable<double> ReadRange(int firstRow, int firstColumn, int lastRow, int lastColumn,
            (int Row, int Column)? exclude = null)
        {
            var visited = new HashSet<(int Row, int Column)>();
            for (var row = Math.Min(firstRow, lastRow); row <= Math.Max(firstRow, lastRow); row++)
            {
                for (var column = Math.Min(firstColumn, lastColumn); column <= Math.Max(firstColumn, lastColumn); column++)
                {
                    if (FindCell(row, column) is { } cell)
                    {
                        if (exclude is { } omitted && row == omitted.Row
                            && FindCell(omitted.Row, omitted.Column)?.StartColumn == cell.StartColumn)
                            continue;
                        if (!visited.Add((row, cell.StartColumn)))
                            continue;
                    }
                    var value = ReadCell(row, column);
                    if (value.HasValue)
                        yield return value.Value;
                }
            }
        }

        internal IEnumerable<double> ReadWordRange(WordReference first, WordReference last, int row, int column)
        {
            if (first.Row.HasValue != last.Row.HasValue || first.Column.HasValue != last.Column.HasValue)
                throw new FormatException("Incompatible Word references.");
            var lastRow = table.Rows.Count - 1;
            var lastColumn = table.Rows.Count == 0 ? -1 : table.Rows.Max(TableGridProjection.RowWidth) - 1;
            if (lastRow < 0 || lastColumn < 0)
                return [];
            return ReadRange(first.Row ?? 0, first.Column ?? 0, last.Row ?? lastRow,
                last.Column ?? lastColumn, (row, column));
        }

        internal IEnumerable<double> ReadDirection(int row, int column, Direction direction)
        {
            var headerRows = 0;
            while (headerRows < table.Rows.Count
                && (table.Rows[headerRows].IsRepeatingHeader || headerRows == 0 && table.Formatting.RepeatHeaderRow))
                headerRows++;
            if (row < headerRows && direction is Direction.Left or Direction.Right)
                yield break;
            var (dr, dc) = direction switch
            {
                Direction.Above => (-1, 0), Direction.Below => (1, 0),
                Direction.Left => (0, -1), _ => (0, 1)
            };
            var origin = FindCell(row, column);
            row += dr;
            column += dc > 0 ? origin?.Span ?? 1 : dc;
            if (direction == Direction.Below && row < headerRows)
                row = headerRows;
            while (row >= headerRows && row < table.Rows.Count && column >= 0
                && FindCell(row, column) is { } cell)
            {
                var value = ReadCell(row, column);
                if (!value.HasValue)
                    yield break;
                yield return value.Value;
                row += dr;
                column = dc < 0 ? cell.StartColumn - 1 : column + (dc > 0 ? cell.Span : 0);
            }
        }
    }

    private readonly record struct WordReference(int? Row, int? Column);

    private sealed class ParseBudget
    {
        internal int Depth;
        internal readonly Dictionary<Table, TableEvaluation> Tables = new(ReferenceEqualityComparer.Instance);
    }

    private static double Aggregate(string name, IReadOnlyList<double> values) => name switch
    {
        "SUM" => values.Sum(),
        "AVERAGE" => values.Count == 0 ? 0 : values.Average(),
        "COUNT" => values.Count,
        "PRODUCT" => values.Count == 0 ? 0 : values.Aggregate(1.0, (a, b) => a * b),
        "MIN" => values.Count == 0 ? 0 : values.Min(),
        "MAX" => values.Count == 0 ? 0 : values.Max(),
        "ABS" when values.Count == 1 => Math.Abs(values[0]),
        "INT" when values.Count == 1 => Math.Floor(values[0]),
        "SIGN" when values.Count == 1 && double.IsFinite(values[0]) => Math.Sign(values[0]),
        "MOD" when values.Count == 2 && values[1] != 0 =>
            values[0] - values[1] * Math.Floor(values[0] / values[1]),
        "ROUND" when values.Count == 2 && values[1] == Math.Truncate(values[1])
            && values[1] >= -15 && values[1] <= 15 =>
            RoundDecimal(values[0], (int)values[1]),
        "IF" when values.Count == 3 => values[0] != 0 ? values[1] : values[2],
        "AND" when values.Count > 0 => values.All(value => value != 0) ? 1 : 0,
        "OR" when values.Count > 0 => values.Any(value => value != 0) ? 1 : 0,
        "NOT" when values.Count == 1 => values[0] == 0 ? 1 : 0,
        "TRUE" when values.Count == 0 => 1,
        "FALSE" when values.Count == 0 => 0,
        _ => throw new FormatException($"Unknown function '{name}'.")
    };

    private static double RoundDecimal(double value, int digits)
    {
        if (digits >= 0)
            return Math.Round(value, digits, MidpointRounding.AwayFromZero);
        var scale = Math.Pow(10, -digits);
        return Math.Round(value / scale, MidpointRounding.AwayFromZero) * scale;
    }

    /// <summary>
    /// Parse a number out of a cell's text, tolerating currency symbols, thousands separators and
    /// surrounding whitespace (e.g. <c>"$1,200.50"</c> → <c>1200.50</c>). Returns false for empty or
    /// non-numeric cells. Parsing is invariant-culture so round-trips are deterministic.
    /// </summary>
    public static bool TryParseCellNumber(string text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (char.IsDigit(ch) || ch is '.' or '-' or '+')
                sb.Append(ch);
            // Skip currency symbols, thousands separators, spaces, percent signs etc.
        }
        var cleaned = sb.ToString();
        // r559: IsFinite as well. The strip above removes every letter, so "NaN" and "Infinity"
        // cannot reach this parser -- they reduce to an empty string. What DOES survive is a long
        // run of digits, which overflows to Infinity on parse (the route r550 found where
        // NumberStyles forbade an exponent and a long paste overflowed anyway). An infinite
        // operand propagates through =SUM(ABOVE) into the field result the document displays;
        // answering false is what this method already does for text it cannot read as a number.
        return cleaned.Length > 0
            && double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value);
    }

    /// <summary>
    /// Format <paramref name="value"/> with the Word number-format picture <paramref name="format"/>
    /// (e.g. <c>#,##0.00</c>, <c>0</c>, <c>0%</c>). A null/empty format renders a general number (no
    /// trailing zeros). Formatting is invariant-culture so results round-trip deterministically.
    /// </summary>
    public static string Format(double value, string? format)
    {
        if (string.IsNullOrWhiteSpace(format))
        {
            // General: integers print without a decimal point; otherwise up to ~10 significant digits.
            return value == Math.Truncate(value) && Math.Abs(value) < 1e15
                ? value.ToString("0", CultureInfo.InvariantCulture)
                : value.ToString("0.##########", CultureInfo.InvariantCulture);
        }
        try
        {
            return value.ToString(format, CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return value.ToString("0.##########", CultureInfo.InvariantCulture);
        }
    }

    // A tiny recursive-descent parser for +,-,*,/ and parentheses over literal numbers. Used for the
    // "plain numeric expression" formula case (e.g. "=2*(3+4)"). Throws FormatException on a syntax error.
    private sealed class ArithmeticParser
    {
        private static readonly Regex WordReferencePattern = new(
            @"^(?:R(?<row>[1-9][0-9]*)?C(?<col>[1-9][0-9]*)?|R(?<onlyRow>[1-9][0-9]*)?|C(?<onlyCol>[1-9][0-9]*)?)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        /// <summary>
        /// Maximum parenthesis/unary-sign nesting accepted. Each level costs a C# stack frame, and
        /// the expression text comes straight out of a w:instrText field instruction in an opened
        /// .docx — so without a cap, a document containing "=((((…1…))))" nested deep enough
        /// overflows the stack. StackOverflowException is uncatchable: it would kill the process
        /// rather than surfacing as the FormatException the caller already handles. The sibling
        /// FreeX formula parser caps its recursion for the same reason.
        /// </summary>
        private const int MaxParseDepth = 128;

        private readonly string _text;
        private int _pos;
        private readonly TableEvaluation? _table;
        private readonly int _row;
        private readonly int _column;
        private readonly ParseBudget _budget;

        private readonly TextDocument? _document;

        private ArithmeticParser(string text, TableEvaluation? table, int row, int column, ParseBudget budget,
            TextDocument? document)
        {
            _text = text;
            _table = table;
            _row = row;
            _column = column;
            _budget = budget;
            _document = document ?? table?.Document;
        }

        public static double Evaluate(string text, TableEvaluation? table = null, int row = 0, int column = 0,
            ParseBudget? budget = null, TextDocument? document = null)
        {
            var parser = new ArithmeticParser(text, table, row, column, budget ?? new ParseBudget(), document);
            var value = parser.ParseExpression();
            parser.SkipWhitespace();
            if (parser._pos != parser._text.Length || !double.IsFinite(value))
                throw new FormatException("Unexpected trailing characters.");
            return value;
        }

        private double ParseExpression()
        {
            var left = ParseSum();
            if (Match('<'))
            {
                if (Match('=')) return left <= ParseSum() ? 1 : 0;
                if (Match('>')) return left != ParseSum() ? 1 : 0;
                return left < ParseSum() ? 1 : 0;
            }
            if (Match('>'))
                return Match('=') ? (left >= ParseSum() ? 1 : 0) : (left > ParseSum() ? 1 : 0);
            if (Match('='))
                return left == ParseSum() ? 1 : 0;
            return left;
        }

        private double ParseSum()
        {
            var value = ParseTerm();
            while (true)
            {
                SkipWhitespace();
                if (Match('+'))
                    value += ParseTerm();
                else if (Match('-'))
                    value -= ParseTerm();
                else
                    return value;
            }
        }

        private double ParseTerm()
        {
            var value = ParseFactor();
            while (true)
            {
                SkipWhitespace();
                if (Match('*'))
                    value *= ParseFactor();
                else if (Match('/'))
                    value /= ParseFactor();
                else
                    return value;
            }
        }

        private double ParseFactor()
        {
            if (++_budget.Depth > MaxParseDepth)
                throw new FormatException("Expression nesting is too deep.");
            try
            {
                SkipWhitespace();
                if (Match('-'))
                    return -ParseFactor();
                if (Match('+'))
                    return ParseFactor();
                return ParsePower();
            }
            finally
            {
                _budget.Depth--;
            }
        }

        private double ParsePower()
        {
            var value = ParsePrimary();
            while (Match('%'))
                value /= 100;
            return Match('^') ? Math.Pow(value, ParseFactor()) : value;
        }

        private double ParsePrimary()
        {
            if (Match('('))
            {
                var value = ParseExpression();
                if (!Match(')'))
                    throw new FormatException("Expected ')'.");
                return value;
            }
            if (_pos < _text.Length && IsLetter(_text[_pos]))
            {
                if (TryReadBookmarkedReference(out var referenced, out var first, out var last))
                {
                    if (first != last || first.Row is not { } targetRow || first.Column is not { } targetColumn)
                        throw new FormatException("Expected a bookmarked cell reference.");
                    return referenced.ReadCell(targetRow, targetColumn) ?? 0;
                }
                if (_document is not null)
                {
                    var identifierStart = _pos;
                    while (_pos < _text.Length && (IsLetter(_text[_pos]) || char.IsDigit(_text[_pos]) || _text[_pos] == '_'))
                        _pos++;
                    var identifier = _text[identifierStart.._pos];
                    SkipWhitespace();
                    var isCall = _pos < _text.Length && _text[_pos] == '(';
                    _pos = identifierStart;
                    if (!isCall && TryBookmarkNumber(identifier, out var number))
                    {
                        _pos += identifier.Length;
                        return number;
                    }
                }
                var referenceStart = _pos;
                if (_table is not null && TryReadWordReference(out var reference)
                    && reference.Row is { } wordRow && reference.Column is { } wordColumn)
                    return _table.ReadCell(wordRow, wordColumn) ?? 0;
                _pos = referenceStart;
                var start = _pos;
                while (_pos < _text.Length && IsLetter(_text[_pos]))
                    _pos++;
                var name = _text[start.._pos];
                if (Match('('))
                    return ParseAggregate(name.ToUpperInvariant());
                if (_table is null)
                    throw new FormatException("No table context.");
                _pos = start;
                var (row, column) = ReadAddress();
                return _table.ReadCell(row, column) ?? 0;
            }
            return ParseNumber();
        }

        private double ParseAggregate(string name)
        {
            if (name == "DEFINED")
                return ParseDefined();
            if (name == "IF")
                return ParseConditional();
            var values = new List<double>();
            SkipWhitespace();
            if (Match(')'))
                return Aggregate(name, values);

            while (true)
            {
                var argumentStart = _pos;
                if (_table is not null && TryReadDirectionArgument(out var direction))
                    values.AddRange(_table.ReadDirection(_row, _column, direction));
                else if (TryReadBookmarkedReference(out var referenced, out var qualifiedFirst, out var qualifiedLast)
                    && IsArgumentBoundary())
                {
                    var sameTable = ReferenceEquals(referenced, _table);
                    values.AddRange(referenced.ReadWordRange(qualifiedFirst, qualifiedLast,
                        sameTable ? _row : -1, sameTable ? _column : -1));
                }
                else if (_table is not null && TryReadWordArgument(out var wordReference, out var end))
                {
                    values.AddRange(_table.ReadWordRange(wordReference, end, _row, _column));
                }
                else
                {
                    _pos = argumentStart;
                    var isRange = TryReadAddress(out var first) && Match(':');
                    if (!isRange)
                        _pos = argumentStart;
                    if (isRange)
                    {
                        if (_table is null)
                            throw new FormatException("No table context.");
                        var last = ReadAddress();
                        values.AddRange(_table.ReadRange(first.Row, first.Column, last.Row, last.Column, (_row, _column)));
                    }
                    else
                        values.Add(ParseExpression());
                }

                if (Match(')'))
                    return Aggregate(name, values);
                if (!Match(','))
                    throw new FormatException("Expected ',' or ')'.");
            }
        }

        private double ParseConditional()
        {
            var arguments = new List<string>();
            var start = _pos;
            var depth = 0;
            while (_pos < _text.Length)
            {
                var ch = _text[_pos++];
                if (ch == '(') depth++;
                else if (ch == ')' && depth-- == 0)
                {
                    arguments.Add(_text[start..(_pos - 1)]);
                    if (arguments.Count != 3 || arguments.Any(string.IsNullOrWhiteSpace))
                        throw new FormatException("IF requires three arguments.");
                    var condition = Evaluate(arguments[0], _table, _row, _column, _budget, _document);
                    return Evaluate(arguments[condition != 0 ? 1 : 2], _table, _row, _column, _budget, _document);
                }
                else if (ch == ',' && depth == 0)
                {
                    arguments.Add(_text[start..(_pos - 1)]);
                    start = _pos;
                }
            }
            throw new FormatException("Expected ')' after IF.");
        }

        private bool TryBookmarkNumber(string name, out double value)
        {
            value = 0;
            return _document is not null && CrossReferences.TryBookmarkedText(_document, name, out var text)
                && double.TryParse(text.Trim(), NumberStyles.Float | NumberStyles.AllowThousands,
                    CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
        }

        private bool TryReadBookmarkedReference(out TableEvaluation referenced,
            out WordReference first, out WordReference last)
        {
            referenced = null!;
            first = last = default;
            var start = _pos;
            SkipWhitespace();
            var nameStart = _pos;
            if (_document is null || _pos >= _text.Length || !IsLetter(_text[_pos]))
                return false;
            while (_pos < _text.Length && (IsLetter(_text[_pos]) || char.IsDigit(_text[_pos]) || _text[_pos] == '_'))
                _pos++;
            var name = _text[nameStart.._pos];
            var nameEnd = _pos;
            SkipWhitespace();
            if (_pos == nameEnd || !TryReadWordReference(out first))
            {
                _pos = start;
                return false;
            }
            last = first;
            if (Match(':') && !TryReadWordReference(out last))
                throw new FormatException("Expected a Word reference after ':'.");

            var target = BookmarkPageResolution.Find(_document, name);
            var table = target is { StoryKind: DocumentFieldStoryKind.MainDocument, BlockIndex: >= 0 } location
                && location.BlockIndex < _document.Blocks.Count ? _document.Blocks[location.BlockIndex] as Table : null;
            if (table is null || target is null || !table.Rows.Any(row => row.Cells.Any(cell =>
                    cell.Paragraphs.Contains(target.Value.Paragraph))))
                throw new FormatException("Bookmark does not identify a table.");
            if (!_budget.Tables.TryGetValue(table, out referenced!))
                _budget.Tables[table] = referenced = new TableEvaluation(table, _document, _budget);
            return true;
        }

        private double ParseDefined()
        {
            var start = _pos;
            var depth = 0;
            while (_pos < _text.Length)
            {
                var ch = _text[_pos++];
                if (ch == '(') depth++;
                else if (ch == ')' && depth-- == 0)
                {
                    var argument = _text[start..(_pos - 1)].Trim();
                    if (argument.Length == 0)
                        throw new FormatException("DEFINED requires an argument.");
                    try
                    {
                        Evaluate(argument, _table, _row, _column, _budget, _document);
                        return 1;
                    }
                    catch (FormatException)
                    {
                        return 0;
                    }
                }
                else if (ch == ',' && depth == 0)
                    throw new FormatException("DEFINED requires one argument.");
            }
            throw new FormatException("Expected ')' after DEFINED.");
        }

        private bool TryReadWordArgument(out WordReference first, out WordReference last)
        {
            var start = _pos;
            last = default;
            if (TryReadWordReference(out first) && IsArgumentBoundary())
            {
                last = first;
                if (!Match(':'))
                    return true;
                // A1 ranges such as C1:C3 are ambiguous with axis names. Keep
                // the established A1 interpretation; Word cell ranges use RnCn.
                if (first.Row.HasValue && first.Column.HasValue)
                {
                    if (!TryReadWordReference(out last))
                        throw new FormatException("Expected a Word reference.");
                    return true;
                }
            }
            _pos = start;
            return false;
        }

        private bool IsArgumentBoundary()
        {
            SkipWhitespace();
            return _pos < _text.Length && _text[_pos] is ':' or ',' or ')';
        }

        private bool TryReadWordReference(out WordReference reference)
        {
            SkipWhitespace();
            var start = _pos;
            while (_pos < _text.Length && (IsLetter(_text[_pos]) || _text[_pos] is >= '0' and <= '9'))
                _pos++;
            var match = WordReferencePattern.Match(_text[start.._pos]);
            reference = default;
            if (!match.Success)
            {
                _pos = start;
                return false;
            }
            int Index(string group, int current)
            {
                var value = match.Groups[group].Value;
                if (value.Length == 0) return current;
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
                    throw new FormatException("Reference is too large.");
                return index - 1;
            }
            var axisRow = match.Groups["onlyRow"].Success || _text[start.._pos].Equals("R", StringComparison.OrdinalIgnoreCase);
            var axisCol = match.Groups["onlyCol"].Success || _text[start.._pos].Equals("C", StringComparison.OrdinalIgnoreCase);
            reference = axisRow ? new(Index("onlyRow", _row), null)
                : axisCol ? new(null, Index("onlyCol", _column))
                : new(Index("row", _row), Index("col", _column));
            return true;
        }

        private bool TryReadDirectionArgument(out Direction direction)
        {
            SkipWhitespace();
            var start = _pos;
            while (_pos < _text.Length && IsLetter(_text[_pos]))
                _pos++;
            var name = _text[start.._pos].ToUpperInvariant();
            SkipWhitespace();
            if (TryDirection(name, out direction) && _pos < _text.Length && _text[_pos] is ',' or ')')
                return true;
            _pos = start;
            return false;
        }

        private static bool IsLetter(char ch) => ch is >= 'A' and <= 'Z' or >= 'a' and <= 'z';

        private (int Row, int Column) ReadAddress() => TryReadAddress(out var address)
            ? address : throw new FormatException("Expected an A1 cell reference.");

        private bool TryReadAddress(out (int Row, int Column) address)
        {
            SkipWhitespace();
            address = default;
            var start = _pos;
            long column = 0;
            while (_pos < _text.Length && IsLetter(_text[_pos]))
            {
                column = column * 26 + char.ToUpperInvariant(_text[_pos++]) - 'A' + 1;
                if (column > int.MaxValue)
                    throw new FormatException("Column reference is too large.");
            }
            var digits = _pos;
            long row = 0;
            while (_pos < _text.Length && _text[_pos] is >= '0' and <= '9')
            {
                row = row * 10 + _text[_pos++] - '0';
                if (row > int.MaxValue)
                    throw new FormatException("Row reference is too large.");
            }
            if (digits == start || _pos == digits || row == 0)
            {
                _pos = start;
                return false;
            }
            address = ((int)row - 1, (int)column - 1);
            return true;
        }

        private double ParseNumber()
        {
            SkipWhitespace();
            var start = _pos;
            while (_pos < _text.Length && (char.IsDigit(_text[_pos]) || _text[_pos] == '.'))
                _pos++;
            if (_pos == start)
                throw new FormatException("Expected a number.");
            return double.Parse(_text[start.._pos], CultureInfo.InvariantCulture);
        }

        private bool Match(char c)
        {
            SkipWhitespace();
            if (_pos < _text.Length && _text[_pos] == c)
            {
                _pos++;
                return true;
            }
            return false;
        }

        private void SkipWhitespace()
        {
            while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos]))
                _pos++;
        }
    }
}
