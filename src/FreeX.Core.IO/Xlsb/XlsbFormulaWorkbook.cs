namespace FreeX.Core.IO.Xlsb;

/// <summary>A defined name as BrtName stores it.</summary>
internal sealed class XlsbDefinedName
{
    public required string Name { get; init; }

    /// <summary>Tab index the name is local to, or -1 for a workbook-level name.</summary>
    public int ScopeSheet { get; init; } = -1;

    public bool IsHidden { get; set; }

    /// <summary>The name stands for a function (add-in, VBA or "_xlfn." function) rather than a formula.</summary>
    public bool IsFunction { get; set; }

    public bool IsFutureFunction { get; set; }

    public bool IsBuiltIn { get; set; }

    public bool IsVbProcedure { get; set; }

    public bool IsXlm { get; set; }

    public int FunctionGroupId { get; set; }

    public string? Comment { get; set; }

    /// <summary>A hidden "_xlpm." entry a LET/LAMBDA parameter refers to.</summary>
    public bool IsParameter => Name.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase);

    /// <summary>Formula text (OOXML form, no "="); null when the name has no formula.</summary>
    public string? Formula { get; set; }
}

/// <summary>A table's geometry, used to turn structured references into cell ranges.</summary>
internal sealed record XlsbTableInfo(
    string Name,
    int SheetIndex,
    XlsbCellRange Range,
    int HeaderRowCount,
    int TotalsRowCount,
    IReadOnlyList<string> Columns)
{
    /// <summary>The table's idList, which PtgList tokens refer to.</summary>
    public int Id { get; init; }

    /// <summary>The table is stored in the file, so formulas can refer to it with PtgList tokens.</summary>
    public bool IsNative { get; set; }
}

/// <summary>
/// The workbook-wide tables BIFF12 formulas index into: sheets, the BrtExternSheet (XTI) list and
/// the BrtName list. Shared by the .xlsb writer and reader.
/// </summary>
internal sealed class XlsbFormulaWorkbook : IXlsbFormulaWorkbook
{
    private readonly List<string> _sheets;
    private readonly List<(int First, int Last)> _externSheets = [];
    private readonly List<XlsbDefinedName> _names = [];
    private readonly List<XlsbTableInfo> _tables = [];

    public XlsbFormulaWorkbook(IEnumerable<string> sheetNames)
    {
        _sheets = sheetNames.ToList();
    }

    public IReadOnlyList<string> Sheets => _sheets;

    /// <summary>The Excel 4.0 macro sheets, by tab index.</summary>
    public HashSet<int> MacroSheets { get; } = [];

    public bool IsMacroSheet(int sheetIndex) => MacroSheets.Contains(sheetIndex);

    public IReadOnlyList<(int First, int Last)> ExternSheets => _externSheets;

    public IReadOnlyList<XlsbDefinedName> Names => _names;

    public List<XlsbTableInfo> Tables => _tables;

    public void AddName(XlsbDefinedName name) => _names.Add(name);

    /// <summary>Extern-sheet entries read from a file, in file order.</summary>
    public void AddExternSheet(int first, int last)
    {
        _externSheets.Add((first, last));
        _externSheetBooks.Add(0);
    }

    // The linked workbook each extern-sheet entry belongs to, by its formula number ([1]); 0 for
    // this workbook.
    private readonly List<int> _externSheetBooks = [];

    private readonly List<XlsbExternalBook> _linkedBooks = [];

    /// <summary>The workbooks this one links to, in formula number order ([1], [2]...).</summary>
    public IReadOnlyList<XlsbExternalBook> LinkedBooks => _linkedBooks;

    /// <summary>A workbook this one links to, numbered next ([1], [2]...).</summary>
    public void AddLinkedBook(XlsbExternalBook book)
    {
        book.Number = _linkedBooks.Count + 1;
        _linkedBooks.Add(book);
    }

    /// <summary>
    /// The extern-sheet entries to write, each with the index of its SUPBOOK: the linked workbooks
    /// come first, in number order, and this workbook after them, as Excel writes them.
    /// </summary>
    public IEnumerable<(int SupBook, int First, int Last)> ExternSheetEntries =>
        _externSheets.Select((entry, index) => (SupBookOf(_externSheetBooks[index]), entry.First, entry.Last));

    /// <summary>The linked workbooks written as SUPBOOK records: those with a part (a DDE or OLE link has none).</summary>
    public IEnumerable<XlsbExternalBook> WrittenLinkedBooks => _linkedBooks.Where(book => book.RelId is not null);

    private int SupBookOf(int book) =>
        _linkedBooks.Take(book == 0 ? _linkedBooks.Count : book - 1).Count(linked => linked.RelId is not null);

    /// <summary>True when an entry of this workbook's own sheets is written.</summary>
    public bool RefersToOwnSheets => _externSheetBooks.Contains(0);

    /// <summary>Index into the extern-sheet table for sheets of linked workbook <paramref name="book"/>; -2 for its names.</summary>
    public int GetLinkedSheetIndex(int book, int firstSheet, int lastSheet)
    {
        for (var index = 0; index < _externSheets.Count; index++)
        {
            if (_externSheetBooks[index] == book && _externSheets[index] == (firstSheet, lastSheet))
                return index;
        }

        _externSheets.Add((firstSheet, lastSheet));
        _externSheetBooks.Add(book);
        return _externSheets.Count - 1;
    }

    /// <summary>A linked workbook by its formula number, or null.</summary>
    public XlsbExternalBook? FindLinkedBook(int number) =>
        number >= 1 && number <= _linkedBooks.Count ? _linkedBooks[number - 1] : null;

    private readonly HashSet<int> _otherWorkbookSheets = [];

    /// <summary>An extern-sheet entry for another workbook or an add-in, read from a file.</summary>
    public void AddOtherWorkbookSheet()
    {
        _otherWorkbookSheets.Add(_externSheets.Count);
        _externSheets.Add((-2, -2));
        _externSheetBooks.Add(-1);
    }

    public bool IsOtherWorkbook(int externSheetIndex) => _otherWorkbookSheets.Contains(externSheetIndex);

    private readonly Dictionary<int, (XlsbExternalBook Book, int First, int Last)> _externalSheets = [];

    /// <summary>
    /// An extern-sheet entry for sheets of another workbook, read from a file. -2 for both sheets
    /// means the workbook itself, as the names it defines use.
    /// </summary>
    public void AddExternalSheet(XlsbExternalBook book, int first, int last)
    {
        _externalSheets[_externSheets.Count] = (book, first, last);
        _externSheets.Add((-2, -2));
        _externSheetBooks.Add(book.Number);
    }

    public bool TryGetExternalSheet(int externSheetIndex, out XlsbExternalBook book, out int firstSheet, out int lastSheet)
    {
        if (_externalSheets.TryGetValue(externSheetIndex, out var entry))
        {
            (book, firstSheet, lastSheet) = entry;
            return true;
        }

        book = null!;
        firstSheet = lastSheet = -1;
        return false;
    }

    public int GetSheetIndex(string sheetName)
    {
        for (var i = 0; i < _sheets.Count; i++)
        {
            if (string.Equals(_sheets[i], sheetName, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    public string GetSheetName(int sheetIndex) =>
        sheetIndex >= 0 && sheetIndex < _sheets.Count ? _sheets[sheetIndex] : "#REF";

    public int GetExternSheetIndex(int firstSheet, int lastSheet) => GetLinkedSheetIndex(0, firstSheet, lastSheet);

    /// <summary>
    /// True for an extern-sheet entry of this workbook whose sheet was deleted: Excel keeps the
    /// entry with -1 for the sheet, and shows a reference through it as #REF!.
    /// </summary>
    public bool IsDeletedSheet(int externSheetIndex) =>
        externSheetIndex >= 0 && externSheetIndex < _externSheets.Count &&
        _externSheetBooks[externSheetIndex] == 0 && !_otherWorkbookSheets.Contains(externSheetIndex) &&
        !_externalSheets.ContainsKey(externSheetIndex) &&
        (_externSheets[externSheetIndex].First == -1 || _externSheets[externSheetIndex].Last == -1);

    public bool TryGetExternSheet(int externSheetIndex, out int firstSheet, out int lastSheet)
    {
        if (externSheetIndex >= 0 && externSheetIndex < _externSheets.Count)
        {
            (firstSheet, lastSheet) = _externSheets[externSheetIndex];
            // -2 marks a reference to another workbook, which this reader does not resolve.
            return firstSheet >= 0 && lastSheet >= 0 && firstSheet < _sheets.Count && lastSheet < _sheets.Count;
        }
        firstSheet = lastSheet = -1;
        return false;
    }

    public int GetOrAddNameIndex(string name, int scopeSheet)
    {
        var local = _names.FindIndex(n => !n.IsFunction && n.ScopeSheet == scopeSheet && scopeSheet >= 0 &&
                                          string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));
        if (local >= 0)
            return local + 1;
        var global = _names.FindIndex(n => !n.IsFunction && n.ScopeSheet < 0 &&
                                           string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));
        if (global >= 0)
            return global + 1;

        // Excel keeps an entry for a name a formula uses before it is defined.
        _names.Add(new XlsbDefinedName { Name = name, ScopeSheet = -1 });
        return _names.Count;
    }

    public int GetOrAddParameterNameIndex(string parameterName)
    {
        var existing = _names.FindIndex(n => n.IsParameter && string.Equals(n.Name, parameterName, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
            return existing + 1;
        _names.Add(new XlsbDefinedName { Name = parameterName, ScopeSheet = -1, IsHidden = true });
        return _names.Count;
    }

    public int? FindDefinedName(string name, int sheetIndex)
    {
        var local = _names.FindIndex(n => !n.IsFunction && !n.IsParameter && n.ScopeSheet == sheetIndex && sheetIndex >= 0 &&
                                          string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));
        if (local >= 0)
            return local + 1;
        var global = _names.FindIndex(n => !n.IsFunction && !n.IsParameter && n.ScopeSheet < 0 &&
                                           string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));
        return global >= 0 ? global + 1 : null;
    }

    public int GetOrAddFunctionNameIndex(string functionName)
    {
        var existing = _names.FindIndex(n => n.IsFunction && string.Equals(n.Name, functionName, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
            return existing + 1;

        var isFuture = functionName.StartsWith(XlsbFunctionTable.FuturePrefix, StringComparison.OrdinalIgnoreCase);
        _names.Add(new XlsbDefinedName
        {
            Name = functionName,
            IsFunction = true,
            IsFutureFunction = isFuture,
            IsHidden = isFuture,
        });
        return _names.Count;
    }

    public bool TryGetName(int nameIndex, out string name, out int scopeSheet, out bool isFunction)
    {
        if (nameIndex >= 1 && nameIndex <= _names.Count)
        {
            var entry = _names[nameIndex - 1];
            name = entry.Name;
            scopeSheet = entry.ScopeSheet;
            isFunction = entry.IsFunction;
            return true;
        }
        name = string.Empty;
        scopeSheet = -1;
        isFunction = false;
        return false;
    }

    public XlsbTableInfo? FindTable(string tableName) =>
        _tables.FirstOrDefault(t => string.Equals(t.Name, tableName, StringComparison.OrdinalIgnoreCase));

    public XlsbTableInfo? FindTable(int id) => _tables.FirstOrDefault(t => t.Id == id);

    public bool TryResolveStructuredReference(string tableName, string specifier, int formulaRow, out int sheetIndex, out XlsbCellRange range)
    {
        sheetIndex = -1;
        range = default;
        var table = _tables.FirstOrDefault(t => string.Equals(t.Name, tableName, StringComparison.OrdinalIgnoreCase));
        if (table is null)
            return false;
        if (!XlsbStructuredReference.TryResolve(table, specifier, formulaRow, out range))
            return false;
        sheetIndex = table.SheetIndex;
        return true;
    }
}

/// <summary>Resolves the bracketed part of a structured reference against a table's geometry.</summary>
internal static class XlsbStructuredReference
{
    public static bool TryResolve(XlsbTableInfo table, string specifier, int formulaRow, out XlsbCellRange range)
    {
        range = default;
        var items = SplitItems(specifier);
        if (items is null)
            return false;

        var headerFirst = table.Range.FirstRow;
        var dataFirst = headerFirst + table.HeaderRowCount;
        var dataLast = table.Range.LastRow - table.TotalsRowCount;
        int firstRow = dataFirst, lastRow = dataLast;
        int firstColumn = table.Range.FirstColumn, lastColumn = table.Range.LastColumn;
        var rowsSet = false;
        var columnsSet = false;

        void AddRows(int first, int last)
        {
            if (!rowsSet)
            {
                firstRow = first;
                lastRow = last;
                rowsSet = true;
            }
            else
            {
                firstRow = Math.Min(firstRow, first);
                lastRow = Math.Max(lastRow, last);
            }
        }

        foreach (var raw in items)
        {
            var item = raw.Trim();
            if (item.Length == 0)
                continue;
            if (item.StartsWith('@'))
            {
                if (formulaRow < dataFirst || formulaRow > dataLast)
                    return false;
                AddRows(formulaRow, formulaRow);
                item = item[1..].Trim();
                if (item.StartsWith('[') && item.EndsWith(']'))
                    item = item[1..^1];
                if (item.Length == 0)
                    continue;
            }

            switch (item.ToUpperInvariant())
            {
                case "#ALL":
                    AddRows(headerFirst, table.Range.LastRow);
                    continue;
                case "#DATA":
                    AddRows(dataFirst, dataLast);
                    continue;
                case "#HEADERS":
                    if (table.HeaderRowCount == 0)
                        return false;
                    AddRows(headerFirst, headerFirst);
                    continue;
                case "#TOTALS":
                    if (table.TotalsRowCount == 0)
                        return false;
                    AddRows(table.Range.LastRow, table.Range.LastRow);
                    continue;
                case "#THIS ROW":
                    if (formulaRow < dataFirst || formulaRow > dataLast)
                        return false;
                    AddRows(formulaRow, formulaRow);
                    continue;
            }

            // Column or column range: Col, or [Col1]:[Col2]
            var parts = SplitColumnRange(item);
            var start = FindColumn(table, parts.Start);
            var end = parts.End is null ? start : FindColumn(table, parts.End);
            if (start < 0 || end < 0 || columnsSet)
                return false;
            firstColumn = table.Range.FirstColumn + Math.Min(start, end);
            lastColumn = table.Range.FirstColumn + Math.Max(start, end);
            columnsSet = true;
        }

        if (lastRow < firstRow)
            return false;
        range = new XlsbCellRange(firstRow, lastRow, firstColumn, lastColumn);
        return true;
    }

    /// <summary>A PtgList's row and column selection ([MS-XLSB] 2.5.98.52).</summary>
    internal readonly record struct ListSelection(int RowType, int Columns, int FirstColumn, int LastColumn);

    public const int RowData = 0x00;
    public const int RowAll = 0x01;
    public const int RowHeaders = 0x02;
    public const int RowDataExplicit = 0x04;
    public const int RowHeadersData = 0x06;
    public const int RowTotals = 0x08;
    public const int RowDataTotals = 0x0C;
    public const int RowCurrent = 0x10;

    /// <summary>Parses the bracketed part of a structured reference into PtgList fields.</summary>
    public static bool TryParseList(XlsbTableInfo table, string specifier, out ListSelection selection)
    {
        selection = default;
        var items = SplitItems(specifier);
        if (items is null)
            return false;

        var rows = 0;
        var current = false;
        int first = -1, last = -1;
        foreach (var raw in items)
        {
            var item = raw.Trim();
            if (item.Length == 0)
                continue;
            if (item.StartsWith('@'))
            {
                current = true;
                item = item[1..].Trim();
                if (item.StartsWith('[') && item.EndsWith(']') && FindClose(item, 0) == item.Length - 1)
                    item = item[1..^1];
                if (item.Length == 0)
                    continue;
            }
            switch (item.ToUpperInvariant())
            {
                case "#ALL": rows |= 0x100; continue;
                case "#DATA": rows |= RowDataExplicit; continue;
                case "#HEADERS": rows |= RowHeaders; continue;
                case "#TOTALS": rows |= RowTotals; continue;
                case "#THIS ROW": current = true; continue;
            }
            if (first >= 0)
                return false;
            var parts = SplitColumnRange(item);
            first = FindColumn(table, parts.Start);
            last = parts.End is null ? first : FindColumn(table, parts.End);
            if (first < 0 || last < 0)
                return false;
            if (last < first)
                (first, last) = (last, first);
        }

        int rowType;
        if (current)
        {
            if (rows != 0)
                return false;
            rowType = RowCurrent;
        }
        else
        {
            rowType = rows switch
            {
                0 => RowData,
                0x100 => RowAll,
                RowHeaders => RowHeaders,
                RowDataExplicit => RowDataExplicit,
                RowHeaders | RowDataExplicit => RowHeadersData,
                RowTotals => RowTotals,
                RowDataExplicit | RowTotals => RowDataTotals,
                _ => -1,
            };
            if (rowType < 0)
                return false;
        }

        var columns = first < 0 ? 0 : first == last ? 1 : 2;
        selection = new ListSelection(rowType, columns, Math.Max(first, 0), Math.Max(last, 0));
        return true;
    }

    /// <summary>Writes a PtgList back as structured reference text, in the form .xlsx files store it.</summary>
    public static string FormatList(XlsbTableInfo table, ListSelection selection)
    {
        var items = new List<string>();
        switch (selection.RowType)
        {
            case RowAll: items.Add("#All"); break;
            case RowHeaders: items.Add("#Headers"); break;
            case RowDataExplicit: items.Add("#Data"); break;
            case RowHeadersData: items.Add("#Headers"); items.Add("#Data"); break;
            case RowTotals: items.Add("#Totals"); break;
            case RowDataTotals: items.Add("#Data"); items.Add("#Totals"); break;
            case RowCurrent: items.Add("#This Row"); break;
        }

        string Column(int index) =>
            index >= 0 && index < table.Columns.Count ? Escape(table.Columns[index]) : throw new XlsbFormulaException("A table reference names a column the table does not have.");

        string? columns = selection.Columns switch
        {
            1 => Column(selection.FirstColumn),
            2 => "[" + Column(selection.FirstColumn) + "]:[" + Column(selection.LastColumn) + "]",
            _ => null,
        };

        if (columns is null)
            return table.Name + (items.Count switch
            {
                0 => "[#Data]",
                1 => "[" + items[0] + "]",
                _ => "[" + string.Join(",", items.Select(i => "[" + i + "]")) + "]",
            });
        if (items.Count == 0)
            return table.Name + "[" + columns + "]";
        var parts = items.Select(i => "[" + i + "]").ToList();
        parts.Add(selection.Columns == 2 ? columns : "[" + columns + "]");
        return table.Name + "[" + string.Join(",", parts) + "]";
    }

    private static string Escape(string column)
    {
        var builder = new System.Text.StringBuilder(column.Length);
        foreach (var c in column)
        {
            if (c is '[' or ']' or '#' or '\'')
                builder.Append('\'');
            builder.Append(c);
        }
        return builder.ToString();
    }

    private static int FindColumn(XlsbTableInfo table, string name)
    {
        var unescaped = Unescape(name.Trim());
        for (var i = 0; i < table.Columns.Count; i++)
        {
            if (string.Equals(table.Columns[i], unescaped, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    private static string Unescape(string name)
    {
        var builder = new System.Text.StringBuilder(name.Length);
        for (var i = 0; i < name.Length; i++)
        {
            if (name[i] == '\'' && i + 1 < name.Length)
                i++;
            builder.Append(name[i]);
        }
        return builder.ToString();
    }

    private static (string Start, string? End) SplitColumnRange(string item)
    {
        if (item.StartsWith('['))
        {
            var close = FindClose(item, 0);
            if (close > 0)
            {
                var first = item[1..close];
                var rest = item[(close + 1)..].Trim();
                if (rest.StartsWith(':'))
                {
                    var second = rest[1..].Trim();
                    if (second.StartsWith('[') && second.EndsWith(']'))
                        second = second[1..^1];
                    return (first, second);
                }
                return (first, null);
            }
        }
        return (item, null);
    }

    private static int FindClose(string text, int open)
    {
        for (var i = open + 1; i < text.Length; i++)
        {
            if (text[i] == '\'')
            {
                i++;
                continue;
            }
            if (text[i] == ']')
                return i;
        }
        return -1;
    }

    // "[Col]" -> ["Col"]; "[[#Headers],[Col]]" -> ["#Headers", "Col"]; "[]" -> []
    private static List<string>? SplitItems(string specifier)
    {
        var text = specifier.Trim();
        if (!text.StartsWith('[') || !text.EndsWith(']'))
            return null;
        var inner = text[1..^1];
        if (!inner.TrimStart().StartsWith('['))
            return [inner];

        var items = new List<string>();
        var i = 0;
        while (i < inner.Length)
        {
            while (i < inner.Length && (inner[i] == ',' || inner[i] == ' '))
                i++;
            if (i >= inner.Length)
                break;
            if (inner[i] != '[')
                return null;
            var close = FindClose(inner, i);
            if (close < 0)
                return null;
            var item = inner[(i + 1)..close];
            i = close + 1;
            // Column range: [A]:[B]
            var save = i;
            while (i < inner.Length && inner[i] == ' ')
                i++;
            if (i < inner.Length && inner[i] == ':')
            {
                i++;
                while (i < inner.Length && inner[i] == ' ')
                    i++;
                if (i < inner.Length && inner[i] == '[')
                {
                    var close2 = FindClose(inner, i);
                    if (close2 < 0)
                        return null;
                    item = "[" + item + "]:[" + inner[(i + 1)..close2] + "]";
                    i = close2 + 1;
                }
            }
            else
            {
                i = save;
            }
            items.Add(item);
        }
        return items;
    }
}
