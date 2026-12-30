using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.AutoFilter;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO;

/// <summary>
/// The criteria of a sheet AutoFilter in the Excel 97-2003 format ([MS-XLS] SORTANDFILTER): an
/// AutoFilterInfo record, a FilterMode record while a filter is applied, an AutoFilter record per
/// filtered column, and for criteria the AutoFilter record cannot hold an AutoFilter12 record with
/// one ContinueFrt12 record per criterion. Measured against what Excel writes (over COM):
/// <list type="bullet">
/// <item>one or two conditions (=n1 OR =n2, n* AND &lt;&gt;n3, &gt;2 AND &lt;8, one value) and top
/// or bottom N items or percent go in the AutoFilter record;</item>
/// <item>a list of more than two values (with "(Blanks)" as a blanks criterion), above or below
/// average, a date period (this month, Q1, M1, ...) and a cell or font color go in an AutoFilter12
/// record, with an AutoFilter record before it that holds no condition;</item>
/// <item>date-group selections (a month or a day of the date tree) are not kept by Excel itself:
/// the hidden rows are saved, the criteria are not.</item>
/// </list>
/// </summary>
internal static class LegacyXlsAutoFilters
{
    internal const short FilterModeSid = 0x009B;
    internal const short AutoFilterInfoSid = 0x009D;
    internal const short AutoFilterSid = 0x009E;
    internal const short AutoFilter12Sid = 0x087E;
    internal const short ContinueFrt12Sid = 0x087F;

    private const byte VtNone = 0x00;
    private const byte VtRk = 0x02;
    private const byte VtNumber = 0x04;
    private const byte VtString = 0x06;
    private const byte VtBoolErr = 0x08;
    private const byte VtBlanks = 0x0C;
    private const byte VtNonBlanks = 0x0E;

    private static readonly string[] Operators =
        ["", "lessThan", "equal", "lessThanOrEqual", "greaterThan", "notEqual", "greaterThanOrEqual"];

    private static readonly Dictionary<uint, string> DynamicTypes = BuildDynamicTypes();

    /// <summary>A column's criteria as records: their data, without the record headers.</summary>
    internal sealed record EncodedColumn(int Entry, List<(short Sid, byte[] Data)> Records);

    /// <summary>The sheet AutoFilter records of a sheet, grouped by the column they filter.</summary>
    internal sealed record SheetFilterRecords(
        List<RecordBase> All,
        Dictionary<int, List<RecordBase>> ByEntry);

    internal static SheetFilterRecords FindSheetFilterRecords(HSSFSheet sheet)
    {
        var all = new List<RecordBase>();
        var byEntry = new Dictionary<int, List<RecordBase>>();
        List<RecordBase>? current = null;
        foreach (var record in sheet.Sheet.Records)
        {
            if (record is not Record { } plain)
            {
                current = null;
                continue;
            }

            switch (plain.Sid)
            {
                case FilterModeSid or AutoFilterInfoSid:
                    all.Add(record);
                    current = null;
                    break;
                case AutoFilterSid when Data(plain) is { Length: >= 2 } data:
                    all.Add(record);
                    current = Entry(byEntry, BinaryPrimitives.ReadUInt16LittleEndian(data));
                    current.Add(record);
                    break;
                // AutoFilter12 records of tables live with the table (FEAT11) and have
                // fWorksheetAutoFilter clear.
                case AutoFilter12Sid when Data(plain) is { Length: >= 36 } data && (BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(34)) & 0x8) != 0:
                    all.Add(record);
                    current = Entry(byEntry, BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(12)));
                    current.Add(record);
                    break;
                case ContinueFrt12Sid when current is not null:
                    all.Add(record);
                    current.Add(record);
                    break;
                default:
                    current = null;
                    break;
            }
        }

        return new SheetFilterRecords(all, byEntry);
    }

    private static List<RecordBase> Entry(Dictionary<int, List<RecordBase>> byEntry, int entry)
    {
        if (!byEntry.TryGetValue(entry, out var list))
            byEntry[entry] = list = [];
        return list;
    }

    internal static byte[]? Data(RecordBase record)
    {
        if (record is UnknownRecord unknown)
            return LegacyXlsFileAdapter.UnknownRecordRawDataField?.GetValue(unknown) as byte[];
        if (record is not Record plain)
            return null;
        var bytes = plain.Serialize();
        return bytes.Length < 4 ? null : bytes[4..];
    }

    /// <summary>Reads the criteria of each filtered column; a column FreeX cannot read is left out.</summary>
    internal static List<WorksheetAutoFilterColumnModel> ReadColumns(SheetFilterRecords records)
    {
        var columns = new List<WorksheetAutoFilterColumnModel>();
        foreach (var (entry, list) in records.ByEntry.OrderBy(pair => pair.Key))
        {
            if (Decode(entry, list) is { } column)
                columns.Add(column);
        }

        return columns;
    }

    internal static WorksheetAutoFilterColumnModel? Decode(int entry, List<RecordBase> records)
    {
        try
        {
            byte[]? autoFilter = null;
            byte[]? autoFilter12 = null;
            var continues = new List<byte[]>();
            foreach (var record in records)
            {
                var data = Data(record);
                if (data is null)
                    return null;
                switch (((Record)record).Sid)
                {
                    case AutoFilterSid:
                        autoFilter = data;
                        break;
                    case AutoFilter12Sid:
                        autoFilter12 = data;
                        break;
                    case ContinueFrt12Sid:
                        continues.Add(data);
                        break;
                }
            }

            return autoFilter12 is not null
                ? DecodeAutoFilter12(entry, autoFilter12, continues)
                : autoFilter is not null ? DecodeAutoFilter(entry, autoFilter) : null;
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or IndexOutOfRangeException or DecoderFallbackException)
        {
            return null;
        }
    }

    private static WorksheetAutoFilterColumnModel? DecodeAutoFilter(int entry, byte[] data)
    {
        var grbit = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2));
        if ((grbit & 0x10) != 0)
        {
            var count = grbit >> 7;
            var threshold = ReadDoper(data, 4, autoFilter12: false, out _);
            return Column(entry, top10: new WorksheetAutoFilterTop10Model(
                Top: (grbit & 0x20) != 0,
                Percent: (grbit & 0x40) != 0,
                Value: count,
                FilterValue: threshold.Number));
        }

        var offset = 24;
        var first = ReadDoper(data, 4, autoFilter12: false, out _);
        var second = ReadDoper(data, 14, autoFilter12: false, out _);
        first = first with { Text = first.Vt == VtString ? ReadStringNoCch(data, ref offset, first.Length) : null };
        second = second with { Text = second.Vt == VtString ? ReadStringNoCch(data, ref offset, second.Length) : null };
        var conditions = new[] { first, second }.Where(doper => doper.Vt != VtNone).ToList();
        if (conditions.Count == 0)
            return null;

        // "Equals" a text without wildcards is a value of the list. The exact-match flag (fCompare)
        // is not used for this: NPOI does not keep it when it reads the record.
        var or = (grbit & 0x3) == 1;
        if ((conditions.Count == 1 || or) &&
            conditions.All(doper => doper.Sign == 2 && (doper.Vt == VtBlanks || doper.Vt == VtString && !HasWildcard(doper.Text!))))
        {
            return Column(
                entry,
                values: conditions.Where(doper => doper.Vt == VtString).Select(doper => doper.Text!).ToList(),
                includeBlank: conditions.Any(doper => doper.Vt == VtBlanks));
        }

        var custom = new List<WorksheetAutoFilterCustomFilterModel>();
        foreach (var doper in conditions)
        {
            if (ToCustomFilter(doper) is not { } filter)
                return null;
            custom.Add(filter);
        }

        return Column(entry, custom: custom, and: !or);
    }

    private static WorksheetAutoFilterColumnModel? DecodeAutoFilter12(int entry, byte[] data, List<byte[]> continues)
    {
        var filterType = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(18));
        var dynamicType = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(22));
        var criteriaCount = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(26));
        var dateGroupCount = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(30));
        if (filterType is 1 or 2)
        {
            if (ReadColor(data.AsSpan(60)) is { } color)
                return Column(entry, color: new WorksheetAutoFilterColorFilterModel(CellColor: filterType == 1, Color: color));
            return data.AsSpan(60).SequenceEqual(filterType == 1 ? NoFillDxf : AutomaticFontDxf)
                ? Column(entry, color: new WorksheetAutoFilterColorFilterModel(CellColor: filterType == 1))
                : null;
        }

        // Icon filters, and date-group selections (which Excel itself does not write), are kept as
        // they are in the file.
        if (filterType != 0 || dateGroupCount != 0 || criteriaCount > continues.Count)
            return null;

        var criteria = new List<Doper>();
        for (var index = 0; index < criteriaCount; index++)
        {
            var part = continues[index];
            var doper = ReadDoper(part, 12, autoFilter12: true, out _);
            var offset = 22;
            if (doper.Vt == VtString)
                doper = doper with { Text = ReadStringNoCch(part, ref offset, doper.Length) };
            criteria.Add(doper);
        }

        if (dynamicType != 0)
        {
            if (!DynamicTypes.TryGetValue(dynamicType, out var type))
                return null;
            return Column(entry, dynamic: new WorksheetAutoFilterDynamicFilterModel(
                Type: type,
                Value: criteria.FirstOrDefault(doper => doper.Vt == VtNumber).Number));
        }

        if (criteria.Count == 0 || criteria.Any(doper => doper.Sign != 2 || doper.Vt is not (VtString or VtBlanks) || doper.Vt == VtString && HasWildcard(doper.Text!)))
            return null;
        return Column(
            entry,
            values: criteria.Where(doper => doper.Vt == VtString).Select(doper => doper.Text!).ToList(),
            includeBlank: criteria.Any(doper => doper.Vt == VtBlanks));
    }

    private static WorksheetAutoFilterCustomFilterModel? ToCustomFilter(Doper doper)
    {
        if (doper.Sign is < 1 or > 6 && doper.Vt is not (VtBlanks or VtNonBlanks))
            return null;
        return doper.Vt switch
        {
            VtNumber or VtRk => new WorksheetAutoFilterCustomFilterModel(Operators[doper.Sign], FormatNumber(doper.Number!.Value)),
            VtString => new WorksheetAutoFilterCustomFilterModel(Operators[doper.Sign], doper.Text),
            VtBoolErr => new WorksheetAutoFilterCustomFilterModel(Operators[doper.Sign], doper.Text),
            VtBlanks => new WorksheetAutoFilterCustomFilterModel("equal", ""),
            VtNonBlanks => new WorksheetAutoFilterCustomFilterModel("notEqual", " "),
            _ => null,
        };
    }

    private static WorksheetAutoFilterColumnModel Column(
        int entry,
        IReadOnlyList<string>? values = null,
        bool includeBlank = false,
        IReadOnlyList<WorksheetAutoFilterCustomFilterModel>? custom = null,
        bool and = false,
        WorksheetAutoFilterTop10Model? top10 = null,
        WorksheetAutoFilterDynamicFilterModel? dynamic = null,
        WorksheetAutoFilterColorFilterModel? color = null) =>
        new(
            entry,
            values ?? [],
            includeBlank,
            custom ?? [],
            and,
            null,
            null,
            top10,
            dynamic,
            color,
            null,
            [],
            null,
            [],
            null);

    private readonly record struct Doper(byte Vt, byte Sign, double? Number, int Length, bool Exact, string? Text);

    private static Doper ReadDoper(byte[] data, int offset, bool autoFilter12, out int next)
    {
        next = offset + 10;
        var vt = data[offset];
        var sign = data[offset + 1];
        var value = data.AsSpan(offset + 2, 8);
        switch (vt)
        {
            case VtNumber:
                return new Doper(vt, sign, BinaryPrimitives.ReadDoubleLittleEndian(value), 0, false, null);
            case VtRk:
                return new Doper(vt, sign, DecodeRk(BinaryPrimitives.ReadInt32LittleEndian(value)), 0, false, null);
            case VtString:
                var at = autoFilter12 ? 0 : 4;
                return new Doper(vt, sign, null, value[at], value[at + 1] != 0, null);
            case VtBoolErr:
                var text = value[1] == 0
                    ? value[0] != 0 ? "TRUE" : "FALSE"
                    : value[0] switch
                    {
                        0x00 => "#NULL!",
                        0x07 => "#DIV/0!",
                        0x0F => "#VALUE!",
                        0x17 => "#REF!",
                        0x1D => "#NAME?",
                        0x24 => "#NUM!",
                        _ => "#N/A",
                    };
                return new Doper(vt, sign, null, 0, false, text);
            default:
                return new Doper(vt, sign, null, 0, false, null);
        }
    }

    private static double DecodeRk(int rk)
    {
        double number = (rk & 0x2) != 0
            ? rk >> 2
            : BitConverter.Int64BitsToDouble((long)(rk & unchecked((int)0xFFFFFFFC)) << 32);
        return (rk & 0x1) != 0 ? number / 100 : number;
    }

    private static string ReadStringNoCch(byte[] data, ref int offset, int count)
    {
        var highByte = (data[offset++] & 1) != 0;
        var length = highByte ? count * 2 : count;
        if (offset + length > data.Length)
            throw new ArgumentOutOfRangeException(nameof(data));
        var text = highByte ? Encoding.Unicode.GetString(data, offset, length) : Encoding.Latin1.GetString(data, offset, length);
        offset += length;
        return text;
    }

    // The fill or font color of a color filter: the RGB of the DXFN12NoCB's foreground color
    // extension (XFExtNoFRT property 4, an RGB XFExtColor).
    private static CellColor? ReadColor(ReadOnlySpan<byte> dxf)
    {
        ReadOnlySpan<byte> marker = [0x04, 0x00, 0x14, 0x00, 0x02, 0x00, 0x00, 0x00];
        var at = dxf.IndexOf(marker);
        if (at < 0 || at + marker.Length + 3 > dxf.Length)
            return null;
        var rgb = dxf[(at + marker.Length)..];
        return new CellColor(rgb[0], rgb[1], rgb[2]);
    }

    /// <summary>
    /// The records for a column's criteria, or null with the reason when the Excel 97-2003 format
    /// cannot hold them.
    /// </summary>
    internal static EncodedColumn? Encode(
        WorksheetAutoFilterColumnModel column,
        GridRange range,
        out string? notSaved)
    {
        notSaved = null;
        var entry = column.ColumnId;
        var ref8 = Ref8(range);
        if (column.IconFilter is not null)
        {
            notSaved = "icon";
            return null;
        }

        if (column.DateGroups.Count > 0)
        {
            notSaved = "date group";
            return null;
        }

        if (column.ColorFilter is { } colorFilter)
        {
            var dxf = colorFilter.Color is { } color
                ? ColorDxf(color)
                : colorFilter.CellColor ? NoFillDxf : AutomaticFontDxf;
            return AutoFilter12(entry, ref8, filterType: colorFilter.CellColor ? 1u : 2u, dynamicType: 0, [], dxf);
        }

        if (column.DynamicFilter is { } dynamicFilter)
        {
            var dynamicType = DynamicTypes.FirstOrDefault(pair => string.Equals(pair.Value, dynamicFilter.Type, StringComparison.OrdinalIgnoreCase)).Key;
            if (dynamicType == 0)
            {
                notSaved = "dynamic";
                return null;
            }

            List<byte[]> criteria = [];
            if (dynamicType is 1 or 2 && dynamicFilter.Value is { } average)
                criteria.Add(NumberDoper(dynamicType == 1 ? (byte)4 : (byte)1, average));
            return AutoFilter12(entry, ref8, 0, dynamicType, criteria, null);
        }

        if (column.Top10 is { } top10)
        {
            var count = (int)Math.Round(top10.Value ?? 10);
            if (count is < 1 or > 500)
            {
                notSaved = "top 10";
                return null;
            }

            var grbit = (ushort)(0x10 | (top10.Top ? 0x20 : 0) | (top10.Percent ? 0x40 : 0) | count << 7);
            var doper = top10.FilterValue is { } threshold ? NumberDoper(top10.Top ? (byte)6 : (byte)3, threshold) : new byte[10];
            return Single(entry, [.. U16((ushort)entry), .. U16(grbit), .. doper, .. new byte[10]]);
        }

        if (column.CustomFilters.Count > 0)
        {
            if (column.CustomFilters.Count > 2)
            {
                notSaved = "custom";
                return null;
            }

            var dopers = new List<(byte[] Doper, byte[]? Text, bool Simple)>();
            foreach (var filter in column.CustomFilters)
            {
                if (CustomDoper(filter) is not { } doper)
                {
                    notSaved = "custom";
                    return null;
                }

                dopers.Add(doper);
            }

            return AutoFilter(entry, dopers, or: !column.CustomFiltersAnd && dopers.Count == 2);
        }

        var values = column.Values;
        var total = values.Count + (column.IncludeBlank ? 1 : 0);
        if (total == 0)
            return null;
        if (values.Any(value => value.Length is 0 or > 255))
        {
            notSaved = "values";
            return null;
        }

        if (total <= 2)
        {
            var dopers = values.Select(value => StringDoper(2, value, autoFilter12: false)).ToList();
            if (column.IncludeBlank)
                dopers.Add(([VtBlanks, 2, 0, 0, 0, 0, 0, 0, 0, 0], null, true));
            return AutoFilter(entry, dopers, or: dopers.Count == 2);
        }

        var list = values.Select(value =>
        {
            var (doper, text, _) = StringDoper(2, value, autoFilter12: true);
            return (byte[])[.. doper, .. text!];
        }).ToList();
        if (column.IncludeBlank)
            list.Add([VtBlanks, 2, 0, 0, 0, 0, 0, 0, 0, 0]);
        return AutoFilter12(entry, ref8, 0, 0, list, null);
    }

    private static EncodedColumn Single(int entry, byte[] autoFilter) =>
        new(entry, [(AutoFilterSid, autoFilter)]);

    private static EncodedColumn AutoFilter(int entry, List<(byte[] Doper, byte[]? Text, bool Simple)> dopers, bool or)
    {
        var grbit = (ushort)((or ? 1 : 0) | (dopers.Count > 0 && dopers[0].Simple ? 0x4 : 0) | (dopers.Count > 1 && dopers[1].Simple ? 0x8 : 0));
        var bytes = new List<byte>();
        bytes.AddRange(U16((ushort)entry));
        bytes.AddRange(U16(grbit));
        bytes.AddRange(dopers.Count > 0 ? dopers[0].Doper : new byte[10]);
        bytes.AddRange(dopers.Count > 1 ? dopers[1].Doper : new byte[10]);
        foreach (var (_, text, _) in dopers)
        {
            if (text is not null)
                bytes.AddRange(text);
        }

        return Single(entry, [.. bytes]);
    }

    // An AutoFilter12 record and its criteria, after an AutoFilter record that holds no condition,
    // as Excel writes them.
    private static EncodedColumn AutoFilter12(int entry, byte[] ref8, uint filterType, uint dynamicType, List<byte[]> criteria, byte[]? dxf)
    {
        var placeholder = Placeholder(entry);
        var main = new List<byte>();
        main.AddRange(FrtRefHeader(AutoFilter12Sid, ref8));
        main.AddRange(U16((ushort)entry));
        main.AddRange(U32(0));
        main.AddRange(U32(filterType));
        main.AddRange(U32(dynamicType));
        main.AddRange(U32(filterType == 0 ? (uint)criteria.Count : 0));
        main.AddRange(U32(0));
        main.AddRange(U16((ushort)(0x8 | (dynamicType != 0 && criteria.Count > 0 ? 0x2 : 0))));
        main.AddRange(U32(0));
        main.AddRange(U32(0xFFFFFFFF));
        main.AddRange(new byte[16]);
        if (dxf is not null)
            main.AddRange(dxf);

        var records = new List<(short, byte[])> { (AutoFilterSid, placeholder), (AutoFilter12Sid, [.. main]) };
        foreach (var criterion in criteria)
            records.Add((ContinueFrt12Sid, [.. FrtRefHeader(ContinueFrt12Sid, ref8), .. criterion]));
        return new EncodedColumn(entry, records);
    }

    private static (byte[] Doper, byte[]? Text, bool Simple)? CustomDoper(WorksheetAutoFilterCustomFilterModel filter)
    {
        var sign = (byte)Math.Max(0, Array.IndexOf(Operators, filter.Operator ?? "equal"));
        if (sign == 0)
            return null;
        var value = filter.Value ?? "";
        if (sign == 2 && value.Length == 0)
            return ([VtBlanks, 2, 0, 0, 0, 0, 0, 0, 0, 0], null, true);
        if (sign == 5 && value == " ")
            return ([VtNonBlanks, 5, 0, 0, 0, 0, 0, 0, 0, 0], null, false);
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            return (NumberDoper(sign, number), null, false);
        if (value.Length is 0 or > 255)
            return null;
        return StringDoper(sign, value, autoFilter12: false);
    }

    private static bool HasWildcard(string value) => value.IndexOfAny(['*', '?']) >= 0;

    private static byte[] NumberDoper(byte sign, double value) =>
        [VtNumber, sign, .. BitConverter.GetBytes(value)];

    // A string condition: Excel marks a comparison without wildcards as exact (fCompare), and an
    // exact "equals" as simple (fSimple1/fSimple2).
    private static (byte[] Doper, byte[]? Text, bool Simple) StringDoper(byte sign, string value, bool autoFilter12)
    {
        var exact = !HasWildcard(value);
        var wide = value.Any(character => character > 0xFF);
        byte[] doper = autoFilter12
            ? [VtString, sign, (byte)value.Length, exact ? (byte)1 : (byte)0, 0, 0, 0, 0, 0, 0]
            : [VtString, sign, 0, 0, 0, 0, (byte)value.Length, exact ? (byte)1 : (byte)0, 0, 0];
        byte[] text = [wide ? (byte)1 : (byte)0, .. wide ? Encoding.Unicode.GetBytes(value) : Encoding.Latin1.GetBytes(value)];
        return (doper, text, exact && sign == 2);
    }

    // DXFN12NoCB of a color filter, as Excel writes it, with the color in its foreground color
    // extension.
    // The dxf Excel writes for a filter by "No Fill" and by "Automatic" font color: no color at all.
    private static readonly byte[] NoFillDxf = Convert.FromHexString("FFFF38A006800000C020");
    private static readonly byte[] AutomaticFontDxf = Convert.FromHexString("FFFF38A006800004C020");

    private static byte[] ColorDxf(CellColor color) =>
    [
        .. Convert.FromHexString("FFFF38A0068000048A040000FFFF000002000400140002000000"),
        color.R, color.G, color.B, 0xFF,
        .. Convert.FromHexString("00000000000000000500140002000000FFFFFFFF0000000000000000"),
    ];

    private static byte[] Ref8(GridRange range) =>
    [
        .. U16((ushort)(range.Start.Row - 1)),
        .. U16((ushort)(range.End.Row - 1)),
        .. U16((ushort)(range.Start.Col - 1)),
        .. U16((ushort)(range.End.Col - 1)),
    ];

    private static byte[] FrtRefHeader(short sid, byte[] ref8) => [.. U16((ushort)sid), .. U16(1), .. ref8];

    private static byte[] U16(ushort value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] U32(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }

    private static string FormatNumber(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>
    /// Writes a sheet's AutoFilter: its records and its hidden _FilterDatabase name. A filter whose
    /// range and criteria are as the file has them keeps its records untouched. A column whose
    /// criteria FreeX could not read keeps its records while the filter still has its range and
    /// rows hidden. Returns a warning for each column whose criteria the format cannot hold.
    /// </summary>
    internal static List<string> Write(Sheet sheet, HSSFWorkbook workbook, HSSFSheet target, int sheetIndex, int maxRows, int maxColumns)
    {
        var warnings = new List<string>();
        var existing = FindSheetFilterRecords(target);
        var name = workbook.Workbook.GetSpecificBuiltinRecord(NameRecord.BUILTIN_FILTER_DB, sheetIndex + 1);
        GridRange? range = null;
        if (sheet.AutoFilter?.Reference is { Length: > 0 } reference)
        {
            try
            {
                range = GridRange.Parse(reference, sheet.Id);
            }
            catch (FormatException)
            {
                // A range FreeX cannot read is not written, and says so, rather than failing the save.
                warnings.Add($"[{sheet.Name}]: The filter range {reference} could not be read and was not saved.");
            }

            if (range is { } parsed && (parsed.End.Row > maxRows || parsed.End.Col > maxColumns))
            {
                warnings.Add($"[{sheet.Name}]: The filter range {reference} is outside the Excel 97-2003 grid and was not saved.");
                range = null;
            }
        }

        if (range is not { } filterRange)
        {
            RemoveRecords(target, existing.All);
            return warnings;
        }

        var sourceRange = name is null ? null : NameRange(workbook, name, sheet.Id);
        var sameRange = sourceRange == filterRange;
        var modelColumns = sheet.AutoFilter!.FilterColumns
            .Where(column => column.ColumnId >= 0 && column.ColumnId < filterRange.End.Col - filterRange.Start.Col + 1)
            .ToList();
        var hasHiddenRows = Enumerable.Range((int)filterRange.Start.Row + 1, (int)(filterRange.End.Row - filterRange.Start.Row))
            .Any(row => sheet.HiddenRows.Contains((uint)row) || sheet.FilterHiddenRows.Contains((uint)row));

        // The records are written again even when nothing changed: NPOI reads the AutoFilter record
        // into fields and drops some (the exact-match flag of a text), so writing it back as read
        // would change it.
        var columns = new SortedDictionary<int, List<Record>>();
        if (sameRange && hasHiddenRows)
        {
            foreach (var (entry, records) in existing.ByEntry)
            {
                if (Decode(entry, records) is null && modelColumns.All(column => column.ColumnId != entry))
                    columns[entry] = KeptRecords(entry, records);
            }
        }

        foreach (var column in modelColumns)
        {
            if (Encode(column, filterRange, out var notSaved) is { } encoded)
            {
                columns[column.ColumnId] = encoded.Records
                    .Select(record => (Record)new UnknownRecord(record.Sid, record.Data))
                    .ToList();
            }
            else if (notSaved is not null)
            {
                var letter = NPOI.SS.Util.CellReference.ConvertNumToColString((int)filterRange.Start.Col - 1 + column.ColumnId);
                warnings.Add($"[{sheet.Name}]: The {notSaved} filter on column {letter} cannot be saved in the Excel 97-2003 format; the rows it hides were saved hidden.");
            }
        }

        var at = RemoveRecords(target, existing.All);
        var sheetRecords = target.Sheet.Records;
        if (at < 0)
            at = target.Sheet.FindFirstRecordLocBySid(DimensionsRecord.sid);
        if (at < 0)
            at = sheetRecords.Count - 1;

        var inserted = new List<RecordBase>();
        if (columns.Count > 0)
            inserted.Add(new FilterModeRecord());
        inserted.Add(new AutoFilterInfoRecord { NumEntries = (short)(filterRange.End.Col - filterRange.Start.Col + 1) });
        foreach (var column in columns.Values)
            inserted.AddRange(column);
        sheetRecords.InsertRange(at, inserted);

        if (!sameRange)
        {
            name ??= workbook.Workbook.CreateBuiltInName(NameRecord.BUILTIN_FILTER_DB, sheetIndex + 1);
            name.IsHiddenName = true;
            name.NameDefinition = NPOI.HSSF.Model.HSSFFormulaParser.Parse(
                $"{QuoteSheetName(sheet.Name)}!{ToAbsolute(filterRange)}",
                workbook,
                NPOI.SS.Formula.FormulaType.NamedRange,
                sheetIndex);
        }

        return warnings;
    }

    // A column's records as the file has them; the AutoFilter record before an AutoFilter12 is
    // written again as the placeholder it is.
    private static List<Record> KeptRecords(int entry, List<RecordBase> records)
    {
        var hasAutoFilter12 = records.Any(record => record is Record { Sid: AutoFilter12Sid });
        return records.Cast<Record>()
            .Select(record => record.Sid == AutoFilterSid && hasAutoFilter12 ? new UnknownRecord(AutoFilterSid, Placeholder(entry)) : record)
            .ToList();
    }

    private static byte[] Placeholder(int entry) =>
        [.. U16((ushort)entry), .. U16(1), VtNone, 2, .. new byte[8], .. new byte[10]];

    // Removes the records and returns the position of the first one, or -1.
    private static int RemoveRecords(HSSFSheet target, List<RecordBase> remove)
    {
        var records = target.Sheet.Records;
        var first = remove.Count == 0 ? -1 : records.IndexOf(remove[0]);
        foreach (var record in remove)
            records.Remove(record);
        return first;
    }

    private static GridRange? NameRange(HSSFWorkbook workbook, NameRecord name, SheetId sheetId)
    {
        if (name.NameDefinition is not [NPOI.SS.Formula.PTG.Area3DPtg area])
            return null;
        return new GridRange(
            new CellAddress(sheetId, (uint)area.FirstRow + 1, (uint)area.FirstColumn + 1),
            new CellAddress(sheetId, (uint)area.LastRow + 1, (uint)area.LastColumn + 1));
    }

    private static string ToAbsolute(GridRange range) =>
        $"${Letter(range.Start.Col)}${range.Start.Row}:${Letter(range.End.Col)}${range.End.Row}";

    private static string Letter(uint column) => NPOI.SS.Util.CellReference.ConvertNumToColString((int)column - 1);

    private static string QuoteSheetName(string name) => "'" + name.Replace("'", "''", StringComparison.Ordinal) + "'";

    private const string SpreadsheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>
    /// A table column's criteria in the sheet AutoFilter's form, or null when it has criteria kept
    /// only as XML the Excel 97-2003 format has no record for.
    /// </summary>
    internal static WorksheetAutoFilterColumnModel? FromTableColumn(StructuredTableFilterColumnModel column)
    {
        WorksheetAutoFilterTop10Model? top10 = null;
        if (column.NativeFilterXmls.Count > 0)
        {
            try
            {
                if (column.NativeFilterXmls.Count != 1 ||
                    System.Xml.Linq.XElement.Parse(column.NativeFilterXmls[0]) is not { } element ||
                    element.Name != System.Xml.Linq.XName.Get("top10", SpreadsheetNs) ||
                    XlsxWorksheetAutoFilterXmlMapper.ReadTop10(element) is not { Value: > 0 } read)
                {
                    return null;
                }

                top10 = read;
            }
            catch (System.Xml.XmlException)
            {
                return null;
            }
        }

        return Column(
            column.ColumnId,
            column.Values,
            column.IncludeBlank,
            column.CustomFilters.Select(filter => new WorksheetAutoFilterCustomFilterModel(filter.Operator, filter.Value)).ToList(),
            column.CustomFiltersAnd,
            top10,
            column.DynamicFilter,
            column.ColorFilter) with
        {
            IconFilter = column.IconFilter,
            DateGroups = column.DateGroups,
        };
    }

    /// <summary>A column's criteria in the form a table keeps them: top 10 as its XML, as FreeX's commands write it.</summary>
    internal static StructuredTableFilterColumnModel ToTableColumn(WorksheetAutoFilterColumnModel column)
    {
        List<string> native = [];
        if (column.Top10 is { } top10)
        {
            var element = new System.Xml.Linq.XElement(System.Xml.Linq.XName.Get("top10", SpreadsheetNs));
            if (!top10.Top)
                element.SetAttributeValue("top", "0");
            if (top10.Percent)
                element.SetAttributeValue("percent", "1");
            element.SetAttributeValue("val", FormatNumber(top10.Value ?? 10));
            if (top10.FilterValue is { } filterValue)
                element.SetAttributeValue("filterVal", FormatNumber(filterValue));
            native.Add(element.ToString(System.Xml.Linq.SaveOptions.DisableFormatting));
        }

        return new StructuredTableFilterColumnModel(
            column.ColumnId,
            column.Values,
            column.IncludeBlank,
            column.CustomFilters.Select(filter => new StructuredTableCustomFilterModel(filter.Operator, filter.Value)).ToList(),
            column.CustomFilters.Count > 1 && column.CustomFiltersAnd,
            null,
            native)
        {
            DynamicFilter = column.DynamicFilter,
            ColorFilter = column.ColorFilter,
        };
    }

    /// <summary>
    /// The records of a table column's criteria: the AutoFilter data that goes in the column's field
    /// of the table (Feature11), and the AutoFilter12 records that follow the table, as Excel writes
    /// them for a table: the AutoFilter's column number is 0 there, and an AutoFilter12 names the
    /// table by its id and is not marked as the sheet's.
    /// </summary>
    internal static (byte[] Field, List<(short Sid, byte[] Data)> AutoFilter12)? EncodeTableColumn(
        WorksheetAutoFilterColumnModel column, GridRange range, uint tableId, out string? notSaved)
    {
        if (Encode(column, range, out notSaved) is not { } encoded)
            return null;

        byte[] field = [];
        var autoFilter12 = new List<(short Sid, byte[] Data)>();
        foreach (var (sid, data) in encoded.Records)
        {
            var bytes = (byte[])data.Clone();
            if (sid == AutoFilterSid)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(bytes, 0);
                var grbit = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2));
                grbit = encoded.Records.Count > 1 ? (ushort)0 : (ushort)(grbit | 0x20);
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2), grbit);
                field = bytes;
            }
            else if (sid == AutoFilter12Sid)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(34), 0);
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(40), tableId);
                autoFilter12.Add((sid, bytes));
            }
            else
            {
                autoFilter12.Add((sid, bytes));
            }
        }

        return (field, autoFilter12);
    }

    /// <summary>The AutoFilter data of a table column whose criteria are in AutoFilter12 records.</summary>
    internal static byte[] TablePlaceholder()
    {
        var bytes = Placeholder(0);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2), 0);
        return bytes;
    }

    /// <summary>A table column's criteria from its field's AutoFilter data and its AutoFilter12 records.</summary>
    internal static WorksheetAutoFilterColumnModel? DecodeTableColumn(int entry, byte[]? field, IEnumerable<(short Sid, byte[] Data)> autoFilter12)
    {
        var records = new List<RecordBase>();
        if (field is { Length: > 0 })
            records.Add(new UnknownRecord(AutoFilterSid, field));
        records.AddRange(autoFilter12.Select(record => new UnknownRecord(record.Sid, record.Data)));
        return records.Count == 0 ? null : Decode(entry, records);
    }

    /// <summary>A text form of a column's criteria, to tell whether the model still has what the file has.</summary>
    internal static string Fingerprint(IEnumerable<WorksheetAutoFilterColumnModel> columns)
    {
        var text = new StringBuilder();
        foreach (var column in columns.OrderBy(column => column.ColumnId))
        {
            text.Append('|').Append(column.ColumnId).Append(':').AppendJoin('\u0001', column.Values)
                .Append(':').Append(column.IncludeBlank).Append(':')
                .AppendJoin('\u0001', column.CustomFilters.Select(filter => (filter.Operator ?? "equal") + "\u0002" + filter.Value))
                .Append(':').Append(column.CustomFilters.Count > 1 && column.CustomFiltersAnd)
                .Append(':').Append(column.Top10 is { } top ? $"{top.Top},{top.Percent},{top.Value}" : "")
                .Append(':').Append(column.DynamicFilter?.Type)
                .Append(':').Append(column.ColorFilter is { } color ? $"{color.CellColor},{color.Color}" : "")
                .Append(':').Append(column.IconFilter is null ? "" : "icon")
                .Append(':').Append(column.DateGroups.Count);
        }

        return text.ToString();
    }

    private static Dictionary<uint, string> BuildDynamicTypes()
    {
        var types = new Dictionary<uint, string>
        {
            [0x01] = "aboveAverage",
            [0x02] = "belowAverage",
            [0x08] = "tomorrow",
            [0x09] = "today",
            [0x0A] = "yesterday",
            [0x0B] = "nextWeek",
            [0x0C] = "thisWeek",
            [0x0D] = "lastWeek",
            [0x0E] = "nextMonth",
            [0x0F] = "thisMonth",
            [0x10] = "lastMonth",
            [0x11] = "nextQuarter",
            [0x12] = "thisQuarter",
            [0x13] = "lastQuarter",
            [0x14] = "nextYear",
            [0x15] = "thisYear",
            [0x16] = "lastYear",
            [0x17] = "yearToDate",
        };
        for (var quarter = 1u; quarter <= 4; quarter++)
            types[0x17 + quarter] = "Q" + quarter.ToString(CultureInfo.InvariantCulture);
        for (var month = 1u; month <= 12; month++)
            types[0x1B + month] = "M" + month.ToString(CultureInfo.InvariantCulture);
        return types;
    }
}
