using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO;

/// <summary>
/// Tables (Excel's "list objects") in the Excel 97-2003 format, as Excel 2007 and later write them
/// ([MS-XLS] FEAT11): a FeatHdr11 record, then for each table a Feature11 record holding its
/// TableFeatureType (name, range, header and totals rows, AutoFilter, and one Feat11FieldDataItem per
/// column), ContinueFrt11 records when that is longer than one record holds, and List12 records with
/// its style (List12TableStyleClientInfo) and display name (List12DisplayName).
/// <para>
/// Checked against Excel over COM: a table saved to .xls by Excel reopens with its name, range,
/// header and totals rows, totals functions, style, stripes and filter buttons. Before this, FreeX
/// showed no table at all from an .xls, and an .xlsx table saved to .xls was lost.
/// </para>
/// <para>
/// Filter criteria are in each column's AutoFilter data and in AutoFilter12 records that name the
/// table (see LegacyXlsAutoFilters). Not covered: a custom totals
/// formula (the totals cell keeps its formula as an ordinary cell formula), and tables tied to a
/// SharePoint list or an XML map, which are kept in the file as they are.
/// </para>
/// </summary>
internal static class LegacyXlsStructuredTables
{
    private const short FeatHdr11Sid = 0x0871;
    private const short Feature11Sid = 0x0872;
    private const short ContinueFrt11Sid = 0x0875;
    private const short List12Sid = 0x0877;
    private const short Feature12Sid = 0x0878;
    private const short AutoFilter12Sid = 0x087E;
    private const short ContinueFrt12Sid = 0x087F;
    private const short SortData12Sid = 0x0895;
    private const short HeaderFooterSid = 0x089C;
    private const ushort SharedFeatureList = 5;
    private const int MaxRecordData = 8224;
    private const int MaxContinueData = 8212;

    // The build Excel writes in rupBuild, with fGoodRupBld set (see WriteTableFeature).
    private const ushort ExcelRupBuild = 0x7809;

    private static readonly string?[] TotalsFunctions =
        [null, "average", "count", "countNums", "max", "min", "sum", "stdDev", "var"];

    private static readonly Regex BuiltInTableStyle =
        new("^TableStyle(Light|Medium|Dark)[0-9]+$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static void Load(HSSFSheet source, Sheet sheet)
    {
        foreach (var table in ReadTables(source.Sheet.Records))
        {
            if (table.Model is { } model)
                sheet.StructuredTables.Add(model(sheet.Id));
        }
    }

    /// <summary>
    /// Gives each calculated column of the sheet's tables its formula, once the cells are loaded. The
    /// file marks a calculated column (fAutoCreateCalcCol) but keeps no formula for it, as Excel
    /// reads the formula from the column's cells; FreeX keeps the formula of the first data row, as
    /// when a formula is typed into the column, so that the mark is written again on a later save and
    /// new rows get the formula.
    /// </summary>
    public static void LoadCalculatedColumns(HSSFSheet source, Sheet sheet)
    {
        foreach (var parsed in ReadTables(source.Sheet.Records))
        {
            if (parsed.CalculatedColumns is not { Count: > 0 } calculated ||
                sheet.StructuredTables.FirstOrDefault(table => table.Id == parsed.IdList) is not { } table)
            {
                continue;
            }

            var firstRow = table.Range.Start.Row + (table.HeaderRowCount is 0 ? 0u : 1u);
            var lastRow = table.TotalsRowShown && table.TotalsRowCount is not 0 && table.Range.End.Row > firstRow
                ? table.Range.End.Row - 1
                : table.Range.End.Row;
            for (var index = 0; index < table.Columns.Count; index++)
            {
                var column = table.Columns[index];
                if (!calculated.Contains(column.Id) || !string.IsNullOrEmpty(column.CalculatedColumnFormula))
                    continue;
                if (ColumnFormula(sheet, table.Range.Start.Col + (uint)index, firstRow, lastRow) is { } formula)
                    table.Columns[index] = column with { CalculatedColumnFormula = formula };
            }
        }
    }

    // The column's formula: the one most of its data rows hold, compared in R1C1 form, as it reads in
    // the first data row. A row changed by hand (a value, or another formula) is an
    // exception to the column, as in Excel, and does not give the new rows its formula; a tie goes to
    // the higher row.
    private static string? ColumnFormula(Sheet sheet, uint col, uint firstRow, uint lastRow)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        string? best = null;
        for (var row = firstRow; row <= lastRow; row++)
        {
            if (sheet.GetCell(new CellAddress(sheet.Id, row, col)) is not { HasFormula: true, FormulaText: { Length: > 0 } formula })
                continue;
            var key = R1C1FormulaConverter.ToR1C1(formula, row, col);
            var count = counts[key] = counts.GetValueOrDefault(key) + 1;
            if (best is null || count > counts[best])
                best = key;
        }

        return best is null ? null : R1C1FormulaConverter.ToA1(best, firstRow, col);
    }

    /// <summary>
    /// Replaces the tables a sheet's records hold with the model's tables. A table the model still
    /// has as it was loaded keeps its records exactly (with its filter criteria); records of tables
    /// this reader does not understand stay as they are, so a SharePoint or XML table is never lost.
    /// Returns the number of tables that could not be written.
    /// </summary>
    public static int Write(Workbook workbook, Sheet modelSheet, HSSFSheet target) =>
        Write(workbook, modelSheet, target, [], out _);

    /// <summary>
    /// As <see cref="Write(Workbook, Sheet, HSSFSheet)"/>; <paramref name="filtersDropped"/> counts the
    /// table columns whose filter criteria the format cannot hold (date groups, icons): in Excel their
    /// rows stay hidden with no filter showing why.
    /// <paramref name="workbookIds"/> holds the table ids the sheets written before this one use, and
    /// gets this sheet's: a table id is unique in the workbook, as Excel keeps it, so a table whose id
    /// an earlier sheet uses (a copied sheet's, or one made in FreeX) gets a new one.
    /// </summary>
    public static int Write(Workbook workbook, Sheet modelSheet, HSSFSheet target, HashSet<uint> workbookIds, out int filtersDropped)
    {
        filtersDropped = 0;
        var records = target.Sheet.Records;
        var existing = ReadTables(records);
        var usedIds = new HashSet<uint>(existing.Where(table => table.Model is null).Select(table => table.IdList));
        var unchanged = new HashSet<uint>();
        foreach (var table in existing.Where(table => table.Model is not null))
        {
            var loaded = Fingerprint(table.Model!(modelSheet.Id));
            if (!workbookIds.Contains(table.IdList) &&
                modelSheet.StructuredTables.Any(model => model.Id == table.IdList && Fingerprint(model) == loaded) &&
                unchanged.Add(table.IdList))
            {
                usedIds.Add(table.IdList);
            }
        }

        var removeRecords = new HashSet<RecordBase>(ReferenceEqualityComparer.Instance);
        var keptFilters = new Dictionary<uint, Dictionary<int, List<Record>>>();
        foreach (var table in existing.Where(table => table.Model is not null && !unchanged.Contains(table.IdList)))
        {
            removeRecords.UnionWith(table.Records);

            // Criteria FreeX could not read keep their records while the table keeps its range and
            // rows hidden. Their records name the column by position and the range, so once the
            // range has changed they are dropped, and reported, since their rows stay hidden.
            if (modelSheet.StructuredTables.FirstOrDefault(model => model.Id == table.IdList) is { HasAutoFilter: true } rewritten &&
                HasFilterHiddenRows(modelSheet, rewritten))
            {
                var unread = UnreadFilterRecords(table.Records, rewritten);
                if (table.Model!(modelSheet.Id).Range == rewritten.Range)
                    keptFilters[table.IdList] = unread;
                else
                    filtersDropped += unread.Count;
            }
        }
        records.RemoveAll(record => removeRecords.Contains(record));

        var skipped = 0;
        var written = new List<Record>();
        var modelIds = workbook.Sheets.SelectMany(sheet => sheet.StructuredTables).Select(table => table.Id).DefaultIfEmpty(0).Max();
        var nextId = Math.Max(
            Math.Max(usedIds.Count == 0 ? 1u : usedIds.Max() + 1, workbookIds.Count == 0 ? 1u : workbookIds.Max() + 1),
            (uint)Math.Max(1, modelIds + 1));
        foreach (var table in modelSheet.StructuredTables)
        {
            if (table.Id > 0 && unchanged.Remove((uint)table.Id))
                continue;

            var id = table.Id > 0 && !usedIds.Contains((uint)table.Id) && !workbookIds.Contains((uint)table.Id) ? (uint)table.Id : nextId++;
            var kept = table.Id > 0 ? keptFilters.GetValueOrDefault((uint)table.Id) : null;
            if (BuildTableRecords(workbook, table, id, kept, ref filtersDropped) is not { } tableRecords)
            {
                skipped++;
                continue;
            }

            usedIds.Add(id);
            written.AddRange(tableRecords);
        }

        workbookIds.UnionWith(usedIds);
        var header = records.FindIndex(record => record is UnknownRecord { Sid: FeatHdr11Sid });
        if (usedIds.Count == 0)
        {
            if (header >= 0)
                records.RemoveAt(header);
            return skipped;
        }

        if (header < 0)
        {
            header = InsertionPoint(records);
            records.Insert(header, new UnknownRecord(FeatHdr11Sid, FeatHdr11(nextId)));
        }

        var at = header + 1;
        while (at < records.Count && IsFeat11BlockRecord(records[at]))
            at++;
        records.InsertRange(at, written);
        return skipped;
    }

    // A row of the table's data hidden in the sheet: as the .xls loader keeps a filter's result.
    // A column whose criteria the format has no record for still counts as filtered.
    private static WorksheetAutoFilterColumnModel FilterPlaceholder(StructuredTableFilterColumnModel column) =>
        new(column.ColumnId, ["\u0001" + string.Join("\u0001", column.NativeFilterXmls)], false, [], false, null, null, null, null, null, null, [], null, [], null);

    private static bool HasFilterHiddenRows(Sheet sheet, StructuredTableModel table)
    {
        var first = table.Range.Start.Row + (table.HeaderRowCount is 0 ? 0u : 1u);
        for (var row = first; row <= table.Range.End.Row; row++)
        {
            if (sheet.HiddenRows.Contains(row) || sheet.FilterHiddenRows.Contains(row))
                return true;
        }

        return false;
    }

    private static string Fingerprint(StructuredTableModel table)
    {
        var text = new StringBuilder();
        text.Append(table.Name).Append('|').Append(table.DisplayName).Append('|').Append(table.Range.ToString())
            .Append('|').Append(table.HasAutoFilter).Append(table.HeaderRowCount is not 0)
            .Append(table.TotalsRowShown && table.TotalsRowCount is not 0).Append(table.InsertRow == true)
            .Append(table.InsertRowShift == true).Append(table.Published == true).Append('|').Append(table.Comment)
            .Append('|').Append(table.StyleName).Append(table.ShowFirstColumn).Append(table.ShowLastColumn)
            .Append(table.ShowRowStripes).Append(table.ShowColumnStripes);
        foreach (var column in table.Columns)
        {
            text.Append('|').Append(column.Id).Append(':').Append(column.Name).Append(':')
                .Append(TotalsFunctionIndex(column.TotalsRowFunction)).Append(':').Append(column.TotalsRowLabel);
        }

        text.Append(LegacyXlsAutoFilters.Fingerprint(table.FilterColumns.Select(column =>
            LegacyXlsAutoFilters.FromTableColumn(column) ?? FilterPlaceholder(column))));
        return text.ToString();
    }

    private static int InsertionPoint(List<RecordBase> records)
    {
        // FEAT11 comes after any FEAT records and before the RECORD12 (HeaderFooter) records and EOF.
        var at = records.FindLastIndex(record => record is EOFRecord);
        if (at < 0)
            at = records.Count;
        while (at > 0 && records[at - 1] is UnknownRecord { Sid: HeaderFooterSid })
            at--;
        return at;
    }

    private static bool IsFeat11BlockRecord(RecordBase record) =>
        record is UnknownRecord { Sid: Feature11Sid or Feature12Sid or ContinueFrt11Sid or List12Sid or AutoFilter12Sid or ContinueFrt12Sid or SortData12Sid };

    private sealed record ParsedTable(
        uint IdList,
        Func<SheetId, StructuredTableModel>? Model,
        List<RecordBase> Records,
        IReadOnlySet<int>? CalculatedColumns = null);

    private static List<ParsedTable> ReadTables(List<RecordBase> records)
    {
        // Group each Feature11/Feature12 with the records that belong to it: its ContinueFrt11
        // records, and the List12, AutoFilter12 and SORTDATA12 records that follow it.
        var groups = new List<(byte[] Feature, List<RecordBase> Records)>();
        var lists = new List<(uint IdList, ushort Lsd, byte[] Data, RecordBase Record)>();
        List<RecordBase>? current = null;
        MemoryStream? feature = null;
        foreach (var record in records)
        {
            if (record is not UnknownRecord unknown || Data(unknown) is not { } data)
            {
                current = null;
                feature = null;
                continue;
            }

            switch (unknown.Sid)
            {
                case Feature11Sid or Feature12Sid:
                    feature = new MemoryStream();
                    feature.Write(data);
                    current = [record];
                    groups.Add((Array.Empty<byte>(), current));
                    break;
                case ContinueFrt11Sid when feature is not null && data.Length >= 12:
                    feature.Write(data, 12, data.Length - 12);
                    current!.Add(record);
                    break;
                case List12Sid when data.Length >= 18:
                    lists.Add((BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(14)), BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(12)), data, record));
                    current?.Add(record);
                    break;
                case AutoFilter12Sid or ContinueFrt12Sid or SortData12Sid:
                    current?.Add(record);
                    break;
                default:
                    current = null;
                    feature = null;
                    continue;
            }

            if (feature is not null && groups.Count > 0)
                groups[^1] = (feature.ToArray(), groups[^1].Records);
        }

        var tables = new List<ParsedTable>();
        foreach (var (featureData, groupRecords) in groups)
        {
            var parsed = TryParse(featureData, lists, groupRecords);
            if (parsed is null)
            {
                tables.Add(new ParsedTable(featureData.Length >= 50 ? BinaryPrimitives.ReadUInt32LittleEndian(featureData.AsSpan(39)) : 0, null, groupRecords));
                continue;
            }

            // List12 records name their table by idList, wherever they are.
            foreach (var list in lists.Where(list => list.IdList == parsed.Value.IdList && !groupRecords.Contains(list.Record)))
                groupRecords.Add(list.Record);
            tables.Add(new ParsedTable(parsed.Value.IdList, parsed.Value.Model, groupRecords, parsed.Value.CalculatedColumns));
        }

        return tables;
    }

    private static byte[]? Data(UnknownRecord record) =>
        LegacyXlsFileAdapter.UnknownRecordRawDataField?.GetValue(record) as byte[];

    private static (uint IdList, Func<SheetId, StructuredTableModel> Model, IReadOnlySet<int> CalculatedColumns)? TryParse(
        byte[] data,
        List<(uint IdList, ushort Lsd, byte[] Data, RecordBase Record)> lists,
        List<RecordBase> groupRecords)
    {
        try
        {
            var reader = new Reader(data, 12);
            if (reader.U16() != SharedFeatureList)
                return null;
            reader.Skip(1 + 4);
            var refCount = reader.U16();
            reader.Skip(4 + 2);
            if (refCount < 1)
                return null;
            var (firstRow, lastRow, firstCol, lastCol) = (reader.U16(), reader.U16(), reader.U16(), reader.U16());
            reader.Skip(8 * (refCount - 1));

            var sourceType = reader.U32();
            var idList = reader.U32();
            var headerRow = reader.U32() != 0;
            var totalsRow = reader.U32() != 0;
            reader.Skip(4 + 4 + 2 + 2);
            var flags = reader.U16();
            var flags2 = reader.U16();
            reader.Skip(12 + 4 + 16);
            // SharePoint (1) and XML-mapped (2) tables carry data FreeX does not model.
            if (sourceType is 1 or 2 || idList == 0)
                return null;

            var hasAutoFilter = (flags & 0x0002) != 0;
            var showInsertRow = (flags & 0x0008) != 0;
            var insertRowShift = (flags & 0x0010) != 0;
            var singleCell = (flags & 0x0200) != 0;
            var loadCspName = (flags & 0x4000) != 0;
            var loadEntryId = (flags2 & 0x0010) != 0;
            var published = (flags2 & 0x0100) != 0;
            var name = reader.String();
            var fieldCount = reader.U16();
            if (loadCspName)
                reader.String();
            if (loadEntryId)
                reader.String();

            var columns = new List<StructuredTableColumnModel>();
            var fieldAutoFilters = new Dictionary<int, byte[]>();
            var calculatedColumns = new HashSet<int>();
            for (var index = 0; index < fieldCount; index++)
            {
                var fieldId = reader.U32();
                reader.Skip(4 + 4);
                var totalsFunction = reader.U32();
                var aggregateFormatSize = reader.U32();
                reader.Skip(4);
                var fieldFlags = reader.U32();
                if ((fieldFlags & 0x0800) != 0)
                    calculatedColumns.Add(checked((int)fieldId));
                var insertRowFormatSize = reader.U32();
                reader.Skip(4);
                reader.String();
                var caption = reader.String();
                reader.Skip(checked((int)aggregateFormatSize));
                reader.Skip(checked((int)insertRowFormatSize));
                if (hasAutoFilter)
                {
                    var autoFilterSize = checked((int)reader.U32());
                    reader.Skip(2);
                    if (autoFilterSize > 0)
                        fieldAutoFilters[index] = data.AsSpan(reader.Position, autoFilterSize).ToArray();
                    reader.Skip(autoFilterSize);
                }

                // An XML map or a SharePoint formula belongs to the table types skipped above.
                if ((fieldFlags & 0x000C) != 0)
                    return null;
                if ((fieldFlags & 0x0080) != 0)
                {
                    if ((fieldFlags & 0x0100) != 0)
                        return null;
                    reader.Skip(reader.U16());
                }

                string? totalsLabel = null;
                if ((fieldFlags & 0x0400) != 0)
                    totalsLabel = reader.String();
                if (sourceType == 3)
                    reader.Skip(4);
                if (!headerRow && !singleCell)
                {
                    reader.Skip(checked((int)reader.U32()));
                    if ((fieldFlags & 0x0200) != 0)
                        reader.String();
                }

                columns.Add(new StructuredTableColumnModel(
                    checked((int)fieldId),
                    caption,
                    TotalsRowLabel: totalsLabel,
                    TotalsRowFunction: totalsFunction < TotalsFunctions.Length ? TotalsFunctions[totalsFunction] : null));
            }

            if (columns.Count != lastCol - firstCol + 1 || lastRow < firstRow || string.IsNullOrEmpty(name))
                return null;

            string? styleName = null;
            bool firstColumn = false, lastColumn = false, rowStripes = false, columnStripes = false;
            string? displayName = null;
            string? comment = null;
            foreach (var list in lists.Where(list => list.IdList == idList))
            {
                var listReader = new Reader(list.Data, 18);
                if (list.Lsd == 1)
                {
                    var styleFlags = listReader.U16();
                    firstColumn = (styleFlags & 0x1) != 0;
                    lastColumn = (styleFlags & 0x2) != 0;
                    rowStripes = (styleFlags & 0x4) != 0;
                    columnStripes = (styleFlags & 0x8) != 0;
                    styleName = listReader.String();
                }
                else if (list.Lsd == 2)
                {
                    displayName = listReader.String();
                    comment = listReader.String();
                }
            }

            var filterColumns = ReadFilterColumns(fieldCount, fieldAutoFilters, groupRecords);
            var tableName = name;
            var tableDisplayName = string.IsNullOrEmpty(displayName) ? name : displayName;
            var tableComment = string.IsNullOrEmpty(comment) ? null : comment;
            return (idList, sheetId =>
            {
                var model = new StructuredTableModel
                {
                    Id = checked((int)idList),
                    Name = tableName,
                    DisplayName = tableDisplayName,
                    Range = new GridRange(
                        new CellAddress(sheetId, firstRow + 1u, firstCol + 1u),
                        new CellAddress(sheetId, lastRow + 1u, lastCol + 1u)),
                    HasAutoFilter = hasAutoFilter,
                    HeaderRowCount = headerRow ? null : 0,
                    TotalsRowShown = totalsRow,
                    TotalsRowCount = totalsRow ? 1 : null,
                    InsertRow = showInsertRow ? true : null,
                    InsertRowShift = insertRowShift ? true : null,
                    Published = published ? true : null,
                    Comment = tableComment,
                    StyleName = styleName,
                    ShowFirstColumn = firstColumn,
                    ShowLastColumn = lastColumn,
                    ShowRowStripes = rowStripes,
                    ShowColumnStripes = columnStripes,
                };
                model.Columns.AddRange(columns);
                model.FilterColumns.AddRange(filterColumns);
                return model;
            }, calculatedColumns);
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException or DecoderFallbackException)
        {
            return null;
        }
    }

    // The criteria of each column: the AutoFilter data in its field, and the AutoFilter12 records
    // (each with its ContinueFrt12 records) that name the column. A column whose criteria FreeX cannot
    // read is left out.
    private static List<StructuredTableFilterColumnModel> ReadFilterColumns(
        int fieldCount,
        Dictionary<int, byte[]> fieldAutoFilters,
        List<RecordBase> groupRecords)
    {
        var autoFilter12 = new Dictionary<int, List<(short Sid, byte[] Data)>>();
        List<(short Sid, byte[] Data)>? current = null;
        foreach (var record in groupRecords)
        {
            if (record is not UnknownRecord unknown || Data(unknown) is not { } recordData)
                continue;
            if (unknown.Sid == AutoFilter12Sid && recordData.Length >= 14)
            {
                var entry = BinaryPrimitives.ReadUInt16LittleEndian(recordData.AsSpan(12));
                if (!autoFilter12.TryGetValue(entry, out current))
                    autoFilter12[entry] = current = [];
                current.Add((AutoFilter12Sid, recordData));
            }
            else if (unknown.Sid == ContinueFrt12Sid && current is not null)
            {
                current.Add((ContinueFrt12Sid, recordData));
            }
            else
            {
                current = null;
            }
        }

        var filterColumns = new List<StructuredTableFilterColumnModel>();
        for (var index = 0; index < fieldCount; index++)
        {
            var field = fieldAutoFilters.GetValueOrDefault(index);
            var extra = autoFilter12.GetValueOrDefault(index) ?? [];
            if (field is null && extra.Count == 0)
                continue;
            if (LegacyXlsAutoFilters.DecodeTableColumn(index, field, extra) is { } column &&
                (column.Values.Count > 0 || column.IncludeBlank || column.CustomFilters.Count > 0 ||
                 column.Top10 is not null || column.DynamicFilter is not null || column.ColorFilter is not null))
            {
                filterColumns.Add(LegacyXlsAutoFilters.ToTableColumn(column));
            }
        }

        return filterColumns;
    }

    // The AutoFilter12 records, by column, of criteria FreeX could not read, for columns the model
    // does not filter.
    private static Dictionary<int, List<Record>> UnreadFilterRecords(List<RecordBase> records, StructuredTableModel model)
    {
        var groups = new Dictionary<int, List<Record>>();
        List<Record>? current = null;
        foreach (var record in records)
        {
            if (record is not UnknownRecord unknown || Data(unknown) is not { } data)
                continue;
            if (unknown.Sid == AutoFilter12Sid && data.Length >= 14)
            {
                var entry = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(12));
                if (!groups.TryGetValue(entry, out current))
                    groups[entry] = current = [];
                current.Add(unknown);
            }
            else if (unknown.Sid == ContinueFrt12Sid && current is not null)
            {
                current.Add(unknown);
            }
            else
            {
                current = null;
            }
        }

        foreach (var (entry, group) in groups.ToList())
        {
            var parts = group.Select(record => (record.Sid, Data((UnknownRecord)record)!));
            if (model.FilterColumns.Any(column => column.ColumnId == entry) ||
                LegacyXlsAutoFilters.DecodeTableColumn(entry, null, parts) is not null)
            {
                groups.Remove(entry);
            }
        }

        return groups;
    }

    private static List<Record>? BuildTableRecords(
        Workbook workbook,
        StructuredTableModel table,
        uint id,
        Dictionary<int, List<Record>>? keptFilters,
        ref int filtersNotSaved)
    {
        var range = table.Range;
        var columnCount = range.End.Col - range.Start.Col + 1;
        if (range.Start.Row < 1 || range.Start.Col < 1 || range.End.Row > 65536 || range.End.Col > 256 ||
            range.End.Row < range.Start.Row || range.End.Col < range.Start.Col ||
            table.Columns.Count != columnCount || table.Columns.Count > 256 ||
            !IsTableName(table.Name) ||
            table.Columns.Any(column => string.IsNullOrEmpty(column.Name) || column.Name.Length > 255 || column.Id <= 0) ||
            table.Columns.Select(column => column.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != table.Columns.Count ||
            table.Columns.Select(column => column.Id).Distinct().Count() != table.Columns.Count)
        {
            return null;
        }

        var hasHeader = table.HeaderRowCount is not 0;
        var hasTotals = table.TotalsRowShown && table.TotalsRowCount is not 0 && range.End.Row > range.Start.Row;
        var hasAutoFilter = table.HasAutoFilter && hasHeader;

        // Each filtered column's AutoFilter data goes in its field; AutoFilter12 records follow the
        // table's block-level List12 record, as Excel writes them.
        var filterFields = new Dictionary<int, byte[]>();
        var filterRecords = new List<Record>();
        if (hasAutoFilter)
        {
            foreach (var (entry, kept) in keptFilters ?? [])
            {
                if (entry < table.Columns.Count)
                {
                    filterFields[entry] = LegacyXlsAutoFilters.TablePlaceholder();
                    filterRecords.AddRange(kept);
                }
            }

            foreach (var filterColumn in table.FilterColumns.OrderBy(column => column.ColumnId))
            {
                if (filterColumn.ColumnId < 0 || filterColumn.ColumnId >= table.Columns.Count || filterFields.ContainsKey(filterColumn.ColumnId))
                    continue;
                if (LegacyXlsAutoFilters.FromTableColumn(filterColumn) is not { } column ||
                    LegacyXlsAutoFilters.EncodeTableColumn(column, range, id, out _) is not { } encoded)
                {
                    filtersNotSaved++;
                    continue;
                }

                if (encoded.Field.Length > 0)
                    filterFields[filterColumn.ColumnId] = encoded.Field;
                filterRecords.AddRange(encoded.AutoFilter12.Select(record => (Record)new UnknownRecord(record.Sid, record.Data)));
            }
        }

        var feature = new Writer();
        feature.U16((ushort)Feature11Sid);
        feature.U16(1);
        feature.Ref8((ushort)(range.Start.Row - 1), (ushort)(range.End.Row - 1), (ushort)(range.Start.Col - 1), (ushort)(range.End.Col - 1));
        feature.U16(SharedFeatureList);
        feature.U8(0);
        feature.U32(0);
        feature.U16(1);
        feature.U32(0);
        feature.U16(0);
        feature.Ref8((ushort)(range.Start.Row - 1), (ushort)(range.End.Row - 1), (ushort)(range.Start.Col - 1), (ushort)(range.End.Col - 1));

        // TableFeatureType, as Excel writes it for a table on a range (lt = 0).
        feature.U32(0);
        feature.U32(id);
        feature.U32(hasHeader ? 1u : 0u);
        feature.U32(hasTotals ? 1u : 0u);
        feature.U32((uint)table.Columns.Max(column => column.Id) + 1);
        feature.U32(64);
        feature.U16(ExcelRupBuild);
        feature.U16(0);
        ushort flags = 0;
        if (hasAutoFilter)
            flags |= 0x0002 | 0x0004;
        if (table.InsertRow == true)
            flags |= 0x0008;
        if (table.InsertRowShift == true && table.InsertRow == true)
            flags |= 0x0010;
        if (table.TotalsRowShown)
            flags |= 0x0040;
        feature.U16(flags);
        // verXL and the fLoadEntryId, fGoodRupBld and unused3 bits exactly as Excel writes them, plus
        // fPublished.
        feature.U16((ushort)(0x00DF | (table.Published == true ? 0x0100 : 0)));
        feature.Zeros(12 + 4 + 16);
        feature.String(table.Name);
        feature.U16((ushort)table.Columns.Count);
        feature.String(id.ToString(CultureInfo.InvariantCulture));
        foreach (var column in table.Columns)
        {
            var function = TotalsFunctionIndex(column.TotalsRowFunction);
            var label = function == 0 && hasTotals && !string.IsNullOrEmpty(column.TotalsRowLabel) ? column.TotalsRowLabel : null;
            if (label is { Length: > 32767 })
                label = label[..32767];
            feature.U32((uint)column.Id);
            feature.U32(0);
            feature.U32(0);
            feature.U32(function);
            feature.U32(0);
            feature.U32(0xFFFFFFFF);
            uint fieldFlags = 0;
            if (hasAutoFilter)
                fieldFlags |= 0x0001;
            if (label is not null)
                fieldFlags |= 0x0400;
            if (!string.IsNullOrEmpty(column.CalculatedColumnFormula))
                fieldFlags |= 0x0800;
            feature.U32(fieldFlags);
            feature.U32(0);
            feature.U32(0xFFFFFFFF);
            feature.String(column.Id.ToString(CultureInfo.InvariantCulture));
            feature.String(column.Name);
            if (hasAutoFilter)
            {
                var autoFilter = filterFields.GetValueOrDefault(table.Columns.IndexOf(column)) ?? [];
                feature.U32((uint)autoFilter.Length);
                feature.U16(0xFFFF);
                feature.Bytes(autoFilter);
            }

            if (label is not null)
                feature.String(label);
            if (!hasHeader)
                feature.U32(0);
        }

        var records = new List<Record>();
        var bytes = feature.ToArray();
        records.Add(new UnknownRecord(Feature11Sid, bytes[..Math.Min(bytes.Length, MaxRecordData)]));
        for (var offset = MaxRecordData; offset < bytes.Length; offset += MaxContinueData)
        {
            var part = new Writer();
            part.U16((ushort)ContinueFrt11Sid);
            part.Zeros(10);
            part.Bytes(bytes.AsSpan(offset, Math.Min(MaxContinueData, bytes.Length - offset)));
            records.Add(new UnknownRecord(ContinueFrt11Sid, part.ToArray()));
        }

        // List12BlockLevel: no block-level formats, as Excel writes it.
        var blockLevel = List12Header(0, id);
        blockLevel.U32(0);
        blockLevel.U32(0xFFFFFFFF);
        blockLevel.U32(0);
        blockLevel.U32(0xFFFFFFFF);
        blockLevel.U32(0);
        blockLevel.U32(0xFFFFFFFF);
        blockLevel.Zeros(12);
        records.Add(new UnknownRecord(List12Sid, blockLevel.ToArray()));
        records.AddRange(filterRecords);

        // An .xls file has no custom table styles: a table using one keeps the look painted on its
        // cells (see StructuredTableStyleSaveScope) and names no style.
        if (table.StyleName is { Length: > 0 and <= 255 } styleName &&
            BuiltInTableStyle.IsMatch(styleName) &&
            !workbook.StructuredTableStyles.Any(style => string.Equals(style.Name, styleName, StringComparison.OrdinalIgnoreCase)))
        {
            var style = List12Header(1, id);
            // fDefaultStyle (0x40) set, as Excel writes it.
            ushort styleFlags = 0x40;
            if (table.ShowFirstColumn)
                styleFlags |= 0x1;
            if (table.ShowLastColumn)
                styleFlags |= 0x2;
            if (table.ShowRowStripes)
                styleFlags |= 0x4;
            if (table.ShowColumnStripes)
                styleFlags |= 0x8;
            style.U16(styleFlags);
            style.String(styleName);
            records.Add(new UnknownRecord(List12Sid, style.ToArray()));
        }

        var displayName = List12Header(2, id);
        displayName.String(string.IsNullOrEmpty(table.DisplayName) ? table.Name : table.DisplayName);
        displayName.String(table.Comment is { Length: > 0 } comment ? comment[..Math.Min(comment.Length, 255)] : "");
        records.Add(new UnknownRecord(List12Sid, displayName.ToArray()));
        return records;
    }

    private static Writer List12Header(ushort lsd, uint id)
    {
        var writer = new Writer();
        writer.U16((ushort)List12Sid);
        writer.Zeros(10);
        writer.U16(lsd);
        writer.U32(id);
        return writer;
    }

    /// <summary>
    /// Sets the next table id (idListNext) of the sheet's FeatHdr11 record, as Excel keeps it: one
    /// more than the largest table id in the workbook, on every sheet with tables.
    /// </summary>
    public static void SetNextId(HSSFSheet target, uint nextId)
    {
        var records = target.Sheet.Records;
        var header = records.FindIndex(record => record is UnknownRecord { Sid: FeatHdr11Sid });
        if (header < 0 || Data((UnknownRecord)records[header]) is not { Length: >= 27 } data ||
            BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(23)) == nextId)
        {
            return;
        }

        var updated = (byte[])data.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(updated.AsSpan(23), nextId);
        records[header] = new UnknownRecord(FeatHdr11Sid, updated);
    }

    private static byte[] FeatHdr11(uint nextId)
    {
        var writer = new Writer();
        writer.U16((ushort)FeatHdr11Sid);
        writer.Zeros(10);
        writer.U16(SharedFeatureList);
        writer.U8(1);
        writer.U32(0xFFFFFFFF);
        writer.U32(0xFFFFFFFF);
        writer.U32(nextId);
        writer.U16(0);
        return writer.ToArray();
    }

    private static uint TotalsFunctionIndex(string? function)
    {
        if (string.IsNullOrEmpty(function))
            return 0;
        for (var index = 1; index < TotalsFunctions.Length; index++)
        {
            if (string.Equals(TotalsFunctions[index], function, StringComparison.OrdinalIgnoreCase))
                return (uint)index;
        }

        // A custom totals formula stays in its cell as an ordinary formula.
        return 0;
    }

    private static bool IsTableName(string name) =>
        name.Length is > 0 and <= 255 && (char.IsLetter(name[0]) || name[0] is '_' or '\\') &&
        name.All(character => char.IsLetterOrDigit(character) || character is '_' or '.' or '\\');

    private sealed class Reader(byte[] data, int offset)
    {
        private int _offset = offset;

        public int Position => _offset;

        public ushort U16()
        {
            var value = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(_offset, 2));
            _offset += 2;
            return value;
        }

        public uint U32()
        {
            var value = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(_offset, 4));
            _offset += 4;
            return value;
        }

        public void Skip(int count)
        {
            if (count < 0 || _offset + count > data.Length)
                throw new ArgumentOutOfRangeException(nameof(count));
            _offset += count;
        }

        /// <summary>An XLUnicodeString: a character count, a high-byte flag, then the characters.</summary>
        public string String()
        {
            var count = U16();
            var highByte = (data[_offset++] & 1) != 0;
            var length = highByte ? count * 2 : count;
            if (_offset + length > data.Length)
                throw new ArgumentOutOfRangeException(nameof(data));
            var text = highByte
                ? Encoding.Unicode.GetString(data, _offset, length)
                : Encoding.Latin1.GetString(data, _offset, length);
            _offset += length;
            return text;
        }
    }

    private sealed class Writer
    {
        private readonly MemoryStream _stream = new();

        public void U8(byte value) => _stream.WriteByte(value);

        public void U16(ushort value)
        {
            Span<byte> buffer = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(buffer, value);
            _stream.Write(buffer);
        }

        public void U32(uint value)
        {
            Span<byte> buffer = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(buffer, value);
            _stream.Write(buffer);
        }

        public void Zeros(int count) => _stream.Write(new byte[count]);

        public void Bytes(ReadOnlySpan<byte> bytes) => _stream.Write(bytes);

        public void Ref8(ushort firstRow, ushort lastRow, ushort firstCol, ushort lastCol)
        {
            U16(firstRow);
            U16(lastRow);
            U16(firstCol);
            U16(lastCol);
        }

        public void String(string text)
        {
            U16((ushort)text.Length);
            if (text.All(character => character <= 0xFF))
            {
                U8(0);
                _stream.Write(Encoding.Latin1.GetBytes(text));
            }
            else
            {
                U8(1);
                _stream.Write(Encoding.Unicode.GetBytes(text));
            }
        }

        public byte[] ToArray() => _stream.ToArray();
    }
}
