using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static class StructuredReferenceResolver
{
    /// <summary>
    /// Resolves a structured reference captured by a formula editor. This normalizes the editor
    /// text and handles the <c>@Column</c> current-row shorthand before falling back to the
    /// ordinary structured-reference resolver.
    /// </summary>
    public static GridRange? ResolveEditorReference(
        Workbook? workbook,
        Sheet? currentSheet,
        CellAddress? currentAddress,
        string? tableName,
        string? selector)
    {
        var normalizedTableName = tableName?.Trim() ?? "";
        var normalizedSelector = selector?.Trim() ?? "";

        if (normalizedSelector.StartsWith('@') && normalizedSelector.Length > 1)
        {
            var address = ResolveCurrentRowColumn(
                workbook,
                currentSheet,
                currentAddress,
                string.IsNullOrWhiteSpace(normalizedTableName) ? null : normalizedTableName,
                normalizedSelector[1..].Trim());

            return address is null ? null : new GridRange(address.Value, address.Value);
        }

        return Resolve(
            workbook,
            currentSheet,
            normalizedTableName,
            normalizedSelector,
            currentAddress);
    }

    public static GridRange? ResolveDataBodyColumn(
        Workbook? workbook,
        Sheet? currentSheet,
        string tableName,
        string columnNameOrSelector,
        CellAddress? currentAddress = null)
        => Resolve(workbook, currentSheet, tableName, columnNameOrSelector, currentAddress);

    public static GridRange? Resolve(
        Workbook? workbook,
        Sheet? currentSheet,
        string tableName,
        string selector,
        CellAddress? currentAddress = null)
    {
        var sheets = workbook is not null
            ? workbook.Sheets
            : currentSheet is not null ? [currentSheet] : [];

        // Table1[[Field 4 ]] is the same column as Table1[Field 4 ]: Excel writes the inner
        // bracket pair when a name has edge spaces or special characters, so one whole-selector
        // bracket group is just an escaped single column name.
        if (IsSingleBracketGroup(selector) && selector.Trim()[1..^1] is var inner &&
            inner.IndexOf('[') < 0 && !inner.TrimStart().StartsWith('#'))
            selector = inner;

        foreach (var sheet in sheets)
        {
            foreach (var table in sheet.StructuredTables)
            {
                if (string.IsNullOrWhiteSpace(tableName))
                {
                    if (currentAddress is null || !sheet.Id.Equals(currentAddress.Value.Sheet))
                        continue;
                    // An unqualified [Column] resolves against the table the formula cell belongs to — which
                    // includes the header and totals rows, not just the data body. A totals-row aggregate such
                    // as =SUBTOTAL(109,[Amount]) must still find the Amount data column.
                    if (currentAddress.Value.Row < table.Range.Start.Row || currentAddress.Value.Row > table.Range.End.Row)
                        continue;
                    if (currentAddress.Value.Col < table.Range.Start.Col || currentAddress.Value.Col > table.Range.End.Col)
                        continue;
                }
                else if (!StructuredTableNameMatches(table, tableName))
                {
                    continue;
                }

                // An empty / whitespace selector — e.g. tblName[] — means the entire data body
                // spanning every column (equivalent to [#Data] across all columns). Excel's structured
                // reference spec defines [] as the data body range for the whole table.
                if (string.IsNullOrWhiteSpace(selector))
                    return DataBodyRange(sheet, table, table.Range.Start.Col, table.Range.End.Col);

                if (TryResolveMultiSectionSelector(sheet, table, selector, out var multiSectionRange))
                    return multiSectionRange;

                if (TryParseCombinedColumnRangeSelector(selector, out var rangeSection, out var rangeStartColumn, out var rangeEndColumn))
                {
                    if (IsThisRowSection(rangeSection))
                    {
                        return ResolveThisRowColumnRange(
                            sheet,
                            table,
                            currentAddress,
                            rangeStartColumn,
                            rangeEndColumn,
                            !string.IsNullOrWhiteSpace(tableName));
                    }

                    return ResolveSectionColumnRange(sheet, table, rangeSection, rangeStartColumn, rangeEndColumn);
                }

                if (TryParseCombinedSelector(selector, out var section, out var columnName))
                {
                    if (IsThisRowSection(section))
                        return ResolveThisRowColumnRange(sheet, table, currentAddress, columnName, columnName, !string.IsNullOrWhiteSpace(tableName));

                    return ResolveSectionColumn(sheet, table, section, columnName);
                }

                // A table column can legitimately be named with text containing a colon (e.g. "Q1:Q2") —
                // that's ordinary header text, not "start:end" range syntax. Real Excel requires the
                // explicit double-bracket form ([[Col1]:[Col2]]) for an actual column range; a bare,
                // un-bracketed "Col1:Col2" selector that exactly matches one existing column's literal
                // name resolves to that column, not to a range from Col1 through Col2.
                var isBareColonSelector = !selector.Contains('[', StringComparison.Ordinal);
                if (!(isBareColonSelector && FindColumnIndex(sheet, table, selector) >= 0) &&
                    TryParseColumnRangeSelector(selector, out var startColumn, out var endColumn))
                    return ResolveSectionColumnRange(sheet, table, "#DATA", startColumn, endColumn);

                if (TryResolveTableSelector(sheet, table, selector) is { } selectedRange)
                    return selectedRange;

                if (IsThisRowSection(selector))
                    return ResolveThisRowColumnRange(
                        sheet,
                        table,
                        currentAddress,
                        FirstColumnNameOrEmpty(sheet, table),
                        LastColumnNameOrEmpty(sheet, table),
                        !string.IsNullOrWhiteSpace(tableName));

                var columnIndex = FindColumnIndex(sheet, table, selector);
                if (columnIndex < 0)
                    return null;

                var col = table.Range.Start.Col + (uint)columnIndex;
                return DataBodyRange(sheet, table, col, col);
            }
        }

        return null;
    }

    public static CellAddress? ResolveCurrentRowColumn(
        Workbook? workbook,
        Sheet? currentSheet,
        CellAddress? currentAddress,
        string? tableName,
        string columnName)
    {
        if (currentAddress is null)
            return null;

        var sheets = workbook is not null
            ? workbook.Sheets
            : currentSheet is not null ? [currentSheet] : [];

        foreach (var sheet in sheets)
        {
            if (string.IsNullOrWhiteSpace(tableName) && !sheet.Id.Equals(currentAddress.Value.Sheet))
                continue;

            foreach (var table in sheet.StructuredTables)
            {
                if (!string.IsNullOrWhiteSpace(tableName) && !StructuredTableNameMatches(table, tableName))
                    continue;
                if (!IsDataBodyRow(table, currentAddress.Value.Row))
                    continue;
                if (string.IsNullOrWhiteSpace(tableName) && (currentAddress.Value.Col < table.Range.Start.Col || currentAddress.Value.Col > table.Range.End.Col))
                    continue;

                var columnIndex = FindColumnIndex(sheet, table, UnwrapCurrentRowSingleColumnBracket(columnName));
                if (columnIndex < 0)
                    return null;

                return new CellAddress(
                    sheet.Id,
                    currentAddress.Value.Row,
                    table.Range.Start.Col + (uint)columnIndex);
            }
        }

        return null;
    }

    // The '@' shorthand's ColumnName is the raw selector text after '@' — for a column name that
    // needs disambiguating (contains a space, or would otherwise be misread), Excel lets you write
    // it with an extra bracket wrap, e.g. Table1[@[Sales Amount]], which the parser stores as
    // ColumnName == "[Sales Amount]" verbatim (see Parser's StructuredCurrentRowReferenceNode
    // construction) rather than stripping the wrap the way the long-form combined-selector path
    // (TryParseCombinedSelector, via ParseCombinedSelectorParts's blanket bracket removal) already
    // does. Without unwrapping here first, FindColumnIndex compares the literal "[Sales Amount]"
    // against the stored column name "Sales Amount" and never matches, so this shorthand always
    // failed with #NAME?. Strip exactly one whole-string bracket wrap — detected by the first ']'
    // being the very last character — so a genuine column-RANGE shorthand ("[Q1]:[Q2]", whose first
    // ']' closes well before the end) is left untouched and falls through to
    // ResolveCurrentRowColumnRange instead.
    private static string UnwrapCurrentRowSingleColumnBracket(string columnName)
    {
        var trimmed = columnName.Trim();
        return IsSingleBracketGroup(trimmed)
            ? trimmed[1..^1]
            : columnName;
    }

    // Resolves the '@' shorthand column-RANGE case (Table1[@[Q1]:[Q2]]) — where columnRangeSelector
    // is the literal bracketed range text "[Q1]:[Q2]" the parser stashed as
    // StructuredCurrentRowReferenceNode.ColumnName — to the current row's slice across that column
    // range. Mirrors the long-form "#This Row" combined-range path (ResolveThisRowColumnRange) so
    // both spellings of a this-row column range behave identically; only called after
    // ResolveCurrentRowColumn's single-column lookup has already failed to match a literal column
    // name (e.g. a column genuinely named "Q1:Q2"), so that literal name keeps taking priority here
    // too.
    public static GridRange? ResolveCurrentRowColumnRange(
        Workbook? workbook,
        Sheet? currentSheet,
        CellAddress? currentAddress,
        string? tableName,
        string columnRangeSelector)
    {
        if (currentAddress is null)
            return null;

        if (!TryParseColumnRangeSelector(columnRangeSelector, out var startColumnName, out var endColumnName))
            return null;

        var sheets = workbook is not null
            ? workbook.Sheets
            : currentSheet is not null ? [currentSheet] : [];

        foreach (var sheet in sheets)
        {
            if (string.IsNullOrWhiteSpace(tableName) && !sheet.Id.Equals(currentAddress.Value.Sheet))
                continue;

            foreach (var table in sheet.StructuredTables)
            {
                if (!string.IsNullOrWhiteSpace(tableName) && !StructuredTableNameMatches(table, tableName))
                    continue;
                if (!IsDataBodyRow(table, currentAddress.Value.Row))
                    continue;
                if (string.IsNullOrWhiteSpace(tableName) && (currentAddress.Value.Col < table.Range.Start.Col || currentAddress.Value.Col > table.Range.End.Col))
                    continue;

                return ResolveThisRowColumnRange(sheet, table, currentAddress, startColumnName, endColumnName, !string.IsNullOrWhiteSpace(tableName));
            }
        }

        return null;
    }

    /// <summary>
    /// Excel's multi-item specifiers such as Table1[[#Headers],[#Data],[Col]] or
    /// Table1[[#Data],[#Totals],[Col]] (optionally without a column, or with a [A]:[B] column range):
    /// the result is the contiguous block spanning every named section.
    /// </summary>
    private static bool TryResolveMultiSectionSelector(Sheet sheet, StructuredTableModel table, string selector, out GridRange? range)
    {
        range = null;
        var parts = ParseCombinedSelectorParts(selector);
        var sectionCount = 0;
        while (sectionCount < parts.Count && parts[sectionCount].StartsWith('#') && !IsThisRowSection(parts[sectionCount]))
            sectionCount++;

        // Only the genuinely multi-section shapes; single-section forms are handled by the existing paths.
        if (sectionCount < 2 || parts.Count - sectionCount > 1)
            return false;

        var hasColumn = parts.Count > sectionCount;
        var sections = new List<GridRange>();
        for (var i = 0; i < sectionCount; i++)
        {
            GridRange? sectionRange;
            if (!hasColumn)
            {
                sectionRange = TryResolveTableSelector(sheet, table, parts[i]);
            }
            else if (parts[sectionCount].Contains(':') && TryParseColumnRangeSelector(parts[sectionCount], out var startColumn, out var endColumn))
            {
                sectionRange = ResolveSectionColumnRange(sheet, table, parts[i], startColumn, endColumn);
            }
            else
            {
                sectionRange = ResolveSectionColumn(sheet, table, parts[i], parts[sectionCount]);
            }

            if (sectionRange is not { } resolved)
                return true; // recognised as multi-section but unresolvable -> range stays null (#REF!/#NAME? upstream)

            sections.Add(resolved);
        }

        var first = sections[0];
        var minRow = first.Start.Row;
        var maxRow = first.End.Row;
        foreach (var section in sections)
        {
            minRow = Math.Min(minRow, section.Start.Row);
            maxRow = Math.Max(maxRow, section.End.Row);
        }

        range = new GridRange(
            new CellAddress(sheet.Id, minRow, first.Start.Col),
            new CellAddress(sheet.Id, maxRow, first.End.Col));
        return true;
    }

    private static GridRange? TryResolveTableSelector(Sheet sheet, StructuredTableModel table, string selector)
    {
        return selector.Trim().ToUpperInvariant() switch
        {
            "#ALL" => new GridRange(
                new CellAddress(sheet.Id, table.Range.Start.Row, table.Range.Start.Col),
                new CellAddress(sheet.Id, table.Range.End.Row, table.Range.End.Col)),
            "#HEADERS" when HeaderRowCount(table) > 0 => new GridRange(
                new CellAddress(sheet.Id, table.Range.Start.Row, table.Range.Start.Col),
                new CellAddress(sheet.Id, table.Range.Start.Row, table.Range.End.Col)),
            "#DATA" => DataBodyRange(sheet, table, table.Range.Start.Col, table.Range.End.Col),
            "#TOTALS" when table.TotalsRowShown => new GridRange(
                new CellAddress(sheet.Id, table.Range.End.Row, table.Range.Start.Col),
                new CellAddress(sheet.Id, table.Range.End.Row, table.Range.End.Col)),
            _ => null
        };
    }

    private static GridRange? ResolveSectionColumn(
        Sheet sheet,
        StructuredTableModel table,
        string section,
        string columnName)
    {
        var columnIndex = FindColumnIndex(sheet, table, columnName);
        if (columnIndex < 0)
            return null;

        var col = table.Range.Start.Col + (uint)columnIndex;
        return section.Trim().ToUpperInvariant() switch
        {
            "#ALL" => new GridRange(
                new CellAddress(sheet.Id, table.Range.Start.Row, col),
                new CellAddress(sheet.Id, table.Range.End.Row, col)),
            "#HEADERS" when HeaderRowCount(table) > 0 => new GridRange(
                new CellAddress(sheet.Id, table.Range.Start.Row, col),
                new CellAddress(sheet.Id, table.Range.Start.Row, col)),
            "#DATA" => DataBodyRange(sheet, table, col, col),
            "#TOTALS" when table.TotalsRowShown => new GridRange(
                new CellAddress(sheet.Id, table.Range.End.Row, col),
                new CellAddress(sheet.Id, table.Range.End.Row, col)),
            _ => null
        };
    }

    private static GridRange? ResolveSectionColumnRange(
        Sheet sheet,
        StructuredTableModel table,
        string section,
        string startColumnName,
        string endColumnName)
    {
        var startColumnIndex = FindColumnIndex(sheet, table, startColumnName);
        var endColumnIndex = FindColumnIndex(sheet, table, endColumnName);
        if (startColumnIndex < 0 || endColumnIndex < 0)
            return null;

        var leftColumnIndex = Math.Min(startColumnIndex, endColumnIndex);
        var rightColumnIndex = Math.Max(startColumnIndex, endColumnIndex);
        var startCol = table.Range.Start.Col + (uint)leftColumnIndex;
        var endCol = table.Range.Start.Col + (uint)rightColumnIndex;

        return section.Trim().ToUpperInvariant() switch
        {
            "#ALL" => new GridRange(
                new CellAddress(sheet.Id, table.Range.Start.Row, startCol),
                new CellAddress(sheet.Id, table.Range.End.Row, endCol)),
            "#HEADERS" when HeaderRowCount(table) > 0 => new GridRange(
                new CellAddress(sheet.Id, table.Range.Start.Row, startCol),
                new CellAddress(sheet.Id, table.Range.Start.Row, endCol)),
            "#DATA" => DataBodyRange(sheet, table, startCol, endCol),
            "#TOTALS" when table.TotalsRowShown => new GridRange(
                new CellAddress(sheet.Id, table.Range.End.Row, startCol),
                new CellAddress(sheet.Id, table.Range.End.Row, endCol)),
            _ => null
        };
    }

    private static GridRange? ResolveThisRowColumnRange(
        Sheet sheet,
        StructuredTableModel table,
        CellAddress? currentAddress,
        string startColumnName,
        string endColumnName,
        bool qualified)
    {
        if (currentAddress is null || (!qualified && !sheet.Id.Equals(currentAddress.Value.Sheet)))
            return null;
        if (!IsDataBodyRow(table, currentAddress.Value.Row))
            return null;
        if (!qualified && (currentAddress.Value.Col < table.Range.Start.Col || currentAddress.Value.Col > table.Range.End.Col))
            return null;

        var startColumnIndex = FindColumnIndex(sheet, table, startColumnName);
        var endColumnIndex = FindColumnIndex(sheet, table, endColumnName);
        if (startColumnIndex < 0 || endColumnIndex < 0)
            return null;

        var leftColumnIndex = Math.Min(startColumnIndex, endColumnIndex);
        var rightColumnIndex = Math.Max(startColumnIndex, endColumnIndex);
        var startCol = table.Range.Start.Col + (uint)leftColumnIndex;
        var endCol = table.Range.Start.Col + (uint)rightColumnIndex;

        return new GridRange(
            new CellAddress(sheet.Id, currentAddress.Value.Row, startCol),
            new CellAddress(sheet.Id, currentAddress.Value.Row, endCol));
    }

    private static bool TryParseCombinedColumnRangeSelector(
        string selector,
        out string section,
        out string startColumnName,
        out string endColumnName)
    {
        section = "";
        startColumnName = "";
        endColumnName = "";

        // R132-fmlstructuredref-columncolon-sectionqualified: unlike ParseCombinedSelectorParts
        // (used below by the single-column combined-selector path), this split must keep each
        // segment's brackets INTACT -- ParseCombinedSelectorParts blindly strips every '[' / ']'
        // from the whole selector before splitting, which makes "[#Data],[Q1:Q2]" (one column
        // literally named "Q1:Q2", escaped in a single bracket pair) and "[#Data],[Q1]:[Q2]" (an
        // actual two-column range) collapse to the exact same bracket-stripped text
        // ("#Data,Q1:Q2") before TryParseColumnRangeSelector ever sees which shape it started as.
        var rawParts = SplitTopLevelSelectorSegments(selector);
        if (rawParts.Count != 2)
            return false;

        var sectionCandidate = StripBrackets(rawParts[0]);
        if (!sectionCandidate.StartsWith('#'))
            return false;

        // A single bracket-wrapped second segment (e.g. "[Q1:Q2]") is the escape form for a
        // column literally named "Q1:Q2" -- see IsSingleBracketGroup's doc comment. It must never
        // be mistaken for a genuine two-column range ("[Q1]:[Q2]", TWO separate bracket groups
        // joined by ':'), which is exactly what happened before: TryParseColumnRangeSelector,
        // handed the already bracket-stripped "Q1:Q2", had no way left to tell the two shapes
        // apart and always parsed it as a range. Returning false here instead lets the caller fall
        // through to TryParseCombinedSelector, which resolves the whole "Q1:Q2" text as the single
        // column it actually names -- the bracketed escape form winning over range interpretation,
        // matching real Excel and mirroring the sibling bare-selector guard a few lines below
        // (isBareColonSelector) for the un-qualified case.
        if (IsSingleBracketGroup(rawParts[1]))
            return false;

        if (!TryParseColumnRangeSelector(rawParts[1], out startColumnName, out endColumnName))
            return false;

        section = sectionCandidate;
        return true;
    }

    /// <summary>
    /// Splits <paramref name="selector"/> on ',' at bracket depth zero, preserving each segment's
    /// raw bracket structure (unlike <see cref="ParseCombinedSelectorParts"/>, which strips every
    /// bracket from the whole string first). Only used by
    /// <see cref="TryParseCombinedColumnRangeSelector"/>, which needs the bracket structure intact
    /// to distinguish a single escaped column name from a genuine two-column range.
    /// </summary>
    private static List<string> SplitTopLevelSelectorSegments(string selector)
    {
        var result = new List<string>();
        var depth = 0;
        var segmentStart = 0;
        for (var i = 0; i < selector.Length; i++)
        {
            switch (selector[i])
            {
                case '[':
                    depth++;
                    break;
                case ']':
                    if (depth > 0)
                        depth--;
                    break;
                case ',' when depth == 0:
                    result.Add(selector[segmentStart..i].Trim());
                    segmentStart = i + 1;
                    break;
            }
        }

        result.Add(selector[segmentStart..].Trim());
        return result.Where(s => s.Length > 0).ToList();
    }

    /// <summary>
    /// True when <paramref name="rawSegment"/> (brackets intact) is exactly ONE contiguous
    /// bracket-wrapped group spanning its whole trimmed text -- e.g. "[Q1:Q2]" -- rather than two
    /// (or more) separate bracket groups joined by other characters, e.g. "[Q1]:[Q2]" (whose first
    /// bracket closes well before the end). Excel's escape mechanism for a column name containing
    /// a colon (or any other structured-reference metacharacter) is exactly this: wrap the WHOLE
    /// name in a single bracket pair, so one enclosing group always wins over range
    /// interpretation.
    /// </summary>
    private static bool IsSingleBracketGroup(string rawSegment)
    {
        var trimmed = rawSegment.Trim();
        if (trimmed.Length < 2 || trimmed[0] != '[' || trimmed[^1] != ']')
            return false;

        var depth = 0;
        for (var i = 0; i < trimmed.Length; i++)
        {
            if (trimmed[i] == '[')
            {
                depth++;
            }
            else if (trimmed[i] == ']')
            {
                depth--;
                if (depth == 0)
                    return i == trimmed.Length - 1;
            }
        }

        return false;
    }

    /// <summary>
    /// Removes the OUTERMOST bracket characters of each bracket group (depth 0 to 1 and back) and
    /// keeps balanced nested brackets as literal column-name text, so a header such as "Amt[1]"
    /// (written <c>[Amt'[1']]</c>, whose lexer-decoded form is <c>[Amt[1]]</c>) survives the strip.
    /// </summary>
    private static string StripBrackets(string text)
    {
        if (text.IndexOfAny(['[', ']']) < 0)
            return text;

        var builder = new System.Text.StringBuilder(text.Length);
        var depth = 0;
        foreach (var c in text)
        {
            if (c == '[')
            {
                if (depth++ == 0)
                    continue;
            }
            else if (c == ']')
            {
                if (depth == 0)
                    continue; // stray closer
                if (--depth == 0)
                    continue;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    private static bool TryParseCombinedSelector(string selector, out string section, out string columnName)
    {
        section = "";
        columnName = "";

        var parts = ParseCombinedSelectorParts(selector);
        if (parts.Count != 2 || !parts[0].StartsWith('#'))
            return false;

        section = parts[0];
        columnName = parts[1];
        return !string.IsNullOrWhiteSpace(columnName);
    }

    private static bool TryParseColumnRangeSelector(string selector, out string startColumnName, out string endColumnName)
    {
        startColumnName = "";
        endColumnName = "";

        var cleaned = StripBrackets(selector);
        var parts = cleaned.Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || parts[0].StartsWith('#') || parts[1].StartsWith('#'))
            return false;

        startColumnName = parts[0];
        endColumnName = parts[1];
        return !string.IsNullOrWhiteSpace(startColumnName) && !string.IsNullOrWhiteSpace(endColumnName);
    }

    private static List<string> ParseCombinedSelectorParts(string selector)
    {
        var cleaned = StripBrackets(selector);
        return cleaned.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    private static string FirstColumnNameOrEmpty(Sheet sheet, StructuredTableModel table) =>
        table.Columns.Count == 0 ? "" : ColumnHeaderText(sheet, table, 0);

    private static string LastColumnNameOrEmpty(Sheet sheet, StructuredTableModel table) =>
        table.Columns.Count == 0 ? "" : ColumnHeaderText(sheet, table, table.Columns.Count - 1);

    private static int FindColumnIndex(Sheet sheet, StructuredTableModel table, string columnName)
    {
        var liveMatch = -1;
        for (var index = 0; index < table.Columns.Count; index++)
        {
            if (string.Equals(ColumnHeaderText(sheet, table, index), columnName, StringComparison.OrdinalIgnoreCase))
            {
                liveMatch = index;
                break;
            }
        }

        // Excel keeps leading/trailing spaces in a column name ("Field 4 " is written
        // Table1[[#This Row],[Field 4 ]]), but selector parsing trims the specifier, so a name
        // that only differs by edge spaces still names that column when nothing matches exactly.
        if (liveMatch < 0 && columnName.Length > 0)
        {
            var trimmedName = columnName.Trim();
            for (var index = 0; index < table.Columns.Count; index++)
            {
                if (string.Equals(ColumnHeaderText(sheet, table, index).Trim(), trimmedName, StringComparison.OrdinalIgnoreCase))
                {
                    liveMatch = index;
                    break;
                }
            }
        }

        // R141-fmlstructuredref-columnrename-reuse: a column whose live header text still equals
        // its OWN stored model Name (i.e. it was never retyped) is the unambiguous, canonical
        // owner of that name -- return it immediately, same as before this fix.
        if (liveMatch >= 0 &&
            string.Equals(table.Columns[liveMatch].Name, ColumnHeaderText(sheet, table, liveMatch), StringComparison.OrdinalIgnoreCase))
        {
            return liveMatch;
        }

        // R132-fmlstructuredref-columnrename-family: an ordinary header-cell edit (there is no
        // dedicated "rename column" command -- see ColumnHeaderText's doc comment and
        // R50-io-table-totals-calc-3-1) updates only the sheet cell's live text; it never syncs
        // StructuredTableColumnModel.Name. The primary pass above already lets the LIVE header
        // text win for a NEW formula typed after the rename (Table1[Revenue]) -- but every
        // formula written BEFORE the rename still literally names the OLD text (Table1[Sales])
        // anywhere in the workbook (another sheet, a named formula, a conditional-format rule, a
        // data-validation rule -- every one of them funnels through this same resolver), and with
        // no live header cell left reading "Sales" that formula would silently stop resolving
        // (#NAME?) the instant the header is retyped. Real Excel instead rewrites the formula text
        // itself; this codebase's structured-reference design resolves live off the header cell
        // (R50) rather than rewriting stored formula text, so the equivalent fix here is to let a
        // selector also match a column's stale-but-still-stored model Name as a fallback -- but
        // ONLY for a column whose header actually WAS renamed (live text differs from the stored
        // name); an unrenamed column is already matched above and must not double-match here.
        //
        // R141-fmlstructuredref-columnrename-reuse: if the header text that got vacated by that
        // rename is later retyped into a DIFFERENT column (a reused name), `liveMatch` above finds
        // that other, unrelated column first -- silently redirecting every pre-existing formula
        // that used to name the true former owner to the column that merely reused its old text.
        // That reused-name column does not truly own this name (its own stored Name differs from
        // what it currently shows, so it is itself a renamed column, not the canonical source of
        // this text) -- so a genuine former owner found here must win over it. Only once no such
        // former owner exists do we fall back to the reused-name liveMatch below.
        for (var index = 0; index < table.Columns.Count; index++)
        {
            var storedName = table.Columns[index].Name;
            if (!string.Equals(storedName, ColumnHeaderText(sheet, table, index), StringComparison.OrdinalIgnoreCase) &&
                string.Equals(storedName, columnName, StringComparison.OrdinalIgnoreCase))
                return index;
        }

        return liveMatch;
    }

    // Resolves the column's EFFECTIVE name for structured-reference matching: the table's header
    // ROW cell text when present (an ordinary EditCellsCommand edit to a header cell — e.g.
    // retyping "Sales" to "Revenue" — updates the sheet cell immediately but nothing currently
    // syncs that back into StructuredTableColumnModel.Name; see R50-io-table-totals-calc-3-1), so
    // structured refs like Table1[Revenue] must match what the user actually sees in the header
    // row rather than the possibly-stale stored column name. Falls back to the stored model name
    // for a headerless table (HeaderRowCount == 0, no header row to read) or a blank header cell.
    private static string ColumnHeaderText(Sheet sheet, StructuredTableModel table, int index)
    {
        var storedName = table.Columns[index].Name;
        if (HeaderRowCount(table) == 0)
            return storedName;

        var headerCol = table.Range.Start.Col + (uint)index;
        return sheet.GetCell(table.Range.Start.Row, headerCol)?.Value is TextValue { Value.Length: > 0 } text
            ? text.Value
            : storedName;
    }

    private static bool IsThisRowSection(string selector) =>
        string.Equals(selector.Trim(), "#THIS ROW", StringComparison.OrdinalIgnoreCase);

    private static GridRange? DataBodyRange(Sheet sheet, StructuredTableModel table, uint startCol, uint endCol)
    {
        var startRow = table.Range.Start.Row + HeaderRowCount(table);
        // table.Range.End.Row is always >= 1 (a table spans at least one row), so this decrement
        // can never underflow. It must run whenever TotalsRowShown regardless of how startRow
        // compares to it -- including the degenerate 0-data-row case (header+totals only, e.g.
        // Range.End.Row == startRow) -- so that the subsequent startRow > endRow check can
        // correctly detect and report an empty data body instead of misclassifying the totals
        // row itself as a data row.
        var endRow = table.TotalsRowShown
            ? table.Range.End.Row - 1
            : table.Range.End.Row;
        if (startRow > endRow)
            return null;

        return new GridRange(
            new CellAddress(sheet.Id, startRow, startCol),
            new CellAddress(sheet.Id, endRow, endCol));
    }

    private static bool IsDataBodyRow(StructuredTableModel table, uint row)
    {
        var startRow = table.Range.Start.Row + HeaderRowCount(table);
        var endRow = table.TotalsRowShown
            ? table.Range.End.Row - 1
            : table.Range.End.Row;
        return startRow <= endRow && row >= startRow && row <= endRow;
    }

    internal static bool IsQualifiedCurrentRowOutsideDataBody(Workbook? workbook, Sheet? currentSheet, CellAddress? address, string? tableName)
    {
        if (address is null || string.IsNullOrWhiteSpace(tableName)) return false;
        var sheets = workbook is not null ? workbook.Sheets : currentSheet is not null ? [currentSheet] : [];
        foreach (var sheet in sheets)
            foreach (var table in sheet.StructuredTables)
                if (StructuredTableNameMatches(table, tableName)) return !IsDataBodyRow(table, address.Value.Row);
        return false;
    }

    // Excel tables normally have a single header row, but headerRowCount="0" (a headerless table)
    // is a supported, round-tripped feature — clamp to the table's actual row span so a headerless
    // table's very first row is treated as data, not silently swallowed as a phantom header.
    private static uint HeaderRowCount(StructuredTableModel table)
    {
        var rowCount = checked((int)table.Range.RowCount);
        return (uint)Math.Clamp(table.HeaderRowCount ?? 1, 0, rowCount);
    }

    private static bool StructuredTableNameMatches(StructuredTableModel table, string name) =>
        string.Equals(table.Name, name, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(table.DisplayName, name, StringComparison.OrdinalIgnoreCase);
}
