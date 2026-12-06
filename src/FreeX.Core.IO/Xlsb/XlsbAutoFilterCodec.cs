using System.Globalization;
using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>
/// AutoFilter records (BrtBeginAFilter ... BrtEndAFilter), shared by worksheets and table parts.
/// </summary>
internal static class XlsbAutoFilterCodec
{
    public static void Write(XlsbRecordWriter writer, XElement autoFilter, XlsbWarnings warnings)
    {
        if (!XlsbCellRange.TryParse(autoFilter.Attr("ref"), out var range))
            return;
        writer.Write(XlsbRecordType.BeginAFilter, new XlsbRecordBuilder().Range(range));
        foreach (var column in autoFilter.Elements(M("filterColumn")))
        {
            var flags = (column.BoolAttr("hiddenButton") ? 0x1 : 0) | (column.BoolAttr("showButton", true) ? 0 : 0x2);
            writer.Write(XlsbRecordType.BeginFilterColumn, new XlsbRecordBuilder().I32(column.IntAttr("colId")).U16(flags));
            if (column.Element(M("filters")) is { } filters)
            {
                writer.Write(XlsbRecordType.BeginFilters, new XlsbRecordBuilder().I32(filters.BoolAttr("blank") ? 1 : 0).I32(0));
                foreach (var filter in filters.Elements(M("filter")))
                    writer.Write(XlsbRecordType.Filter, new XlsbRecordBuilder().WideString(filter.Attr("val") ?? string.Empty));
                if (filters.Elements(M("dateGroupItem")).Any())
                    warnings.Add("[xlsb]: AutoFilter date-group selections are not written to .xlsb files yet.");
                writer.Write(XlsbRecordType.EndFilters);
            }
            else if (column.Element(M("customFilters")) is { } customFilters)
            {
                writer.Write(XlsbRecordType.BeginCustomFilters, new XlsbRecordBuilder().I32(customFilters.BoolAttr("and") ? 1 : 0));
                foreach (var filter in customFilters.Elements(M("customFilter")))
                    writer.Write(XlsbRecordType.CustomFilter, BuildCustomFilter(filter));
                writer.Write(XlsbRecordType.EndCustomFilters);
            }
            else if (column.Elements().Any())
            {
                warnings.Add("[xlsb]: Top 10, color, icon and dynamic AutoFilter criteria are not written to .xlsb files yet.");
            }
            writer.Write(XlsbRecordType.EndFilterColumn);
        }
        if (autoFilter.Element(M("sortState")) is not null)
            warnings.Add("[xlsb]: AutoFilter sort state is not written to .xlsb files yet.");
        writer.Write(XlsbRecordType.EndAFilter);
    }

    private static XlsbRecordBuilder BuildCustomFilter(XElement filter)
    {
        var op = filter.Attr("operator") switch
        {
            "lessThan" => 1,
            "lessThanOrEqual" => 3,
            "greaterThan" => 4,
            "notEqual" => 5,
            "greaterThanOrEqual" => 6,
            _ => 2,
        };
        var value = filter.Attr("val") ?? string.Empty;
        var b = new XlsbRecordBuilder();
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            return b.U8(0x04).U8(op).F64(number);
        if (value.Length == 0 && op == 2)
            return b.U8(0x0C).U8(op).Zeros(8);
        if (value.Length == 0 && op == 5)
            return b.U8(0x0E).U8(op).Zeros(8);
        return b.U8(0x06).U8(op).Zeros(8).WideString(value);
    }

    /// <summary>Reads the AutoFilter that starts at <paramref name="index"/>, leaving it on the end record.</summary>
    public static XElement Read(IReadOnlyList<XlsbRecord> records, ref int index)
    {
        var autoFilter = new XElement(M("autoFilter"), new XAttribute("ref", new XlsbPayloadReader(records[index].Data).Range().ToString()));
        XElement? filterColumn = null, filters = null;
        for (index++; index < records.Count; index++)
        {
            var r = new XlsbPayloadReader(records[index].Data);
            switch (records[index].Type)
            {
                case XlsbRecordType.EndAFilter:
                    return autoFilter;
                case XlsbRecordType.BeginFilterColumn:
                {
                    var colId = r.I32();
                    var flags = r.U16();
                    filterColumn = new XElement(M("filterColumn"), new XAttribute("colId", colId));
                    if ((flags & 0x1) != 0) filterColumn.SetAttributeValue("hiddenButton", "1");
                    if ((flags & 0x2) != 0) filterColumn.SetAttributeValue("showButton", "0");
                    autoFilter.Add(filterColumn);
                    break;
                }
                case XlsbRecordType.BeginFilters:
                    filters = new XElement(M("filters"));
                    if (r.I32() != 0) filters.SetAttributeValue("blank", "1");
                    filterColumn?.Add(filters);
                    break;
                case XlsbRecordType.Filter:
                    filters?.Add(new XElement(M("filter"), new XAttribute("val", r.WideString())));
                    break;
                case XlsbRecordType.BeginCustomFilters:
                    filters = new XElement(M("customFilters"));
                    if (r.I32() != 0) filters.SetAttributeValue("and", "1");
                    filterColumn?.Add(filters);
                    break;
                case XlsbRecordType.CustomFilter:
                    filters?.Add(ReadCustomFilter(r));
                    break;
            }
        }
        return autoFilter;
    }

    private static readonly string[] FilterOperators = ["", "lessThan", "equal", "lessThanOrEqual", "greaterThan", "notEqual", "greaterThanOrEqual"];

    private static XElement ReadCustomFilter(XlsbPayloadReader r)
    {
        var type = r.U8();
        var op = r.U8();
        var filter = new XElement(M("customFilter"));
        if (op is > 0 and < 7 && op != 2)
            filter.SetAttributeValue("operator", FilterOperators[op]);
        switch (type)
        {
            case 0x04:
                filter.SetAttributeValue("val", Num(r.F64()));
                break;
            case 0x06:
                r.Skip(8);
                filter.SetAttributeValue("val", r.WideString());
                break;
            case 0x08:
            {
                var boolOrError = r.U8();
                r.Skip(7);
                filter.SetAttributeValue("val", boolOrError != 0 ? "TRUE" : "FALSE");
                break;
            }
            case 0x0C:
            case 0x0E:
                filter.SetAttributeValue("val", string.Empty);
                break;
        }
        return filter;
    }
}
