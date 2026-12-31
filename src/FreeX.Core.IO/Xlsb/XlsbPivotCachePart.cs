using System.Globalization;
using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>Thrown when a PivotTable or PivotCache uses something the .xlsb converter does not encode.</summary>
internal sealed class XlsbPivotNotSupportedException(string reason) : Exception(reason);

/// <summary>
/// Converts PivotCache definition and records parts between SpreadsheetML and BIFF12
/// ([MS-XLSB] 2.1.7.38/2.1.7.39). Worksheet-range and named-range sources with plain shared items
/// are covered; grouped fields, calculated fields and OLAP/external sources are not.
/// </summary>
internal static class XlsbPivotCachePart
{
    public const string DefinitionContentType = "application/vnd.ms-excel.pivotCacheDefinition";
    public const string RecordsContentType = "application/vnd.ms-excel.pivotCacheRecords";
    public const string DefinitionXmlContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.pivotCacheDefinition+xml";
    public const string RecordsXmlContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.pivotCacheRecords+xml";

    // BrtBeginPCDFAtbl flags.
    private const int AtblTextEtc = 0x0001, AtblNonDates = 0x0002, AtblDate = 0x0004, AtblText = 0x0008, AtblBlank = 0x0010;
    private const int AtblMixed = 0x0020, AtblNumber = 0x0040, AtblInteger = 0x0080, AtblMinMax = 0x0100, AtblLongText = 0x0200;

    private static readonly (string Text, byte Code)[] Errors =
    [
        ("#NULL!", 0x00), ("#DIV/0!", 0x07), ("#VALUE!", 0x0F), ("#REF!", 0x17), ("#NAME?", 0x1D),
        ("#NUM!", 0x24), ("#N/A", 0x2A), ("#GETTING_DATA", 0x2B),
    ];

    /// <summary>How a cache field's values appear in a BrtPCRRecord (shared item index or an inline value).</summary>
    internal enum RecordValueKind { Index, Number, Date, Text }

    // ---------------------------------------------------------------- write

    /// <summary>Checks the definition can be written; throws <see cref="XlsbPivotNotSupportedException"/> otherwise.</summary>
    public static void Validate(XElement definition)
    {
        var source = definition.Element(M("cacheSource"));
        if (source?.Attr("type") is not (null or "worksheet"))
            throw new XlsbPivotNotSupportedException("its source is not a worksheet range");
        var sheetSource = source?.Element(M("worksheetSource"));
        if (source is null || sheetSource is null || sheetSource.Attribute(Rel + "id") is not null)
            throw new XlsbPivotNotSupportedException("its source is in another workbook");
        if (sheetSource.Attr("name") is null && !XlsbCellRange.TryParse(sheetSource.Attr("ref"), out _))
            throw new XlsbPivotNotSupportedException("its source range is not valid");
        if (definition.Element(M("cacheHierarchies")) is not null || definition.Element(M("kpis")) is not null)
            throw new XlsbPivotNotSupportedException("it is an OLAP PivotTable");
        if (definition.Element(M("calculatedItems")) is not null || definition.Element(M("calculatedMembers")) is not null)
            throw new XlsbPivotNotSupportedException("it has calculated items");
        foreach (var field in definition.Element(M("cacheFields"))?.Elements(M("cacheField")) ?? [])
        {
            if (field.Element(M("fieldGroup")) is not null)
                throw new XlsbPivotNotSupportedException("it has grouped fields");
            if (field.Attr("formula") is not null)
                throw new XlsbPivotNotSupportedException("it has calculated fields");
            if (field.IntAttr("mappingCount") > 0 || field.Element(M("mpMap")) is not null)
                throw new XlsbPivotNotSupportedException("it has OLAP member property fields");
        }
    }

    public static byte[] WriteDefinition(XElement definition, string? recordsRelId)
    {
        Validate(definition);
        using var stream = new MemoryStream();
        var writer = new XlsbRecordWriter(stream);
        var b = new XlsbRecordBuilder();

        // BrtBeginPivotCacheDef
        var saveData = recordsRelId is not null && definition.BoolAttr("saveData", true);
        var flags1 = (saveData ? 0x01 : 0)
                     | (definition.BoolAttr("invalid") ? 0x02 : 0)
                     | (definition.BoolAttr("refreshOnLoad") || !saveData ? 0x04 : 0)
                     | (definition.BoolAttr("optimizeMemory") ? 0x08 : 0)
                     | (definition.BoolAttr("enableRefresh", true) ? 0x10 : 0)
                     | (definition.BoolAttr("backgroundQuery") ? 0x20 : 0)
                     | (definition.BoolAttr("upgradeOnRefresh") ? 0x40 : 0)
                     | (definition.BoolAttr("tupleCache") ? 0x80 : 0);
        var refreshedBy = definition.Attr("refreshedBy");
        var flags2 = (refreshedBy is not null ? 0x01 : 0)
                     | (saveData ? 0x02 : 0)
                     | (definition.BoolAttr("supportSubquery") ? 0x04 : 0)
                     | (definition.BoolAttr("supportAdvancedDrill") ? 0x08 : 0);
        b.Clear()
            .U8(definition.IntAttr("refreshedVersion"))
            .U8(definition.IntAttr("minRefreshableVersion"))
            .U8(definition.IntAttr("createdVersion"))
            .U8(flags1)
            .I32(definition.IntAttr("missingItemsLimit", -1))
            .F64(definition.DoubleAttr("refreshedDate"))
            .U8(flags2)
            .I32(saveData ? definition.IntAttr("recordCount") : 0);
        if (refreshedBy is not null)
            b.WideString(refreshedBy);
        if (saveData)
            b.WideString(recordsRelId);
        if (refreshedBy is null)
            b.I32(0);
        writer.Write(XlsbRecordType.BeginPivotCacheDef, b);

        // Source: BrtBeginPCDSource + BrtBeginPCDSheetSource
        var sheetSource = definition.Element(M("cacheSource"))!.Element(M("worksheetSource"))!;
        writer.Write(XlsbRecordType.BeginPCDSource, b.Clear().I32(0).I32(definition.Element(M("cacheSource"))!.IntAttr("connectionId")));
        var sheet = sheetSource.Attr("sheet");
        var name = sheetSource.Attr("name");
        if (name is not null)
        {
            var builtIn = name.StartsWith("_xlnm.", StringComparison.OrdinalIgnoreCase);
            b.Clear().U8(1).U8(builtIn ? 1 : 0).U8(sheet is not null ? 0x02 : 0);
            if (sheet is not null) b.WideString(sheet);
            b.WideString(builtIn ? name["_xlnm.".Length..] : name);
        }
        else
        {
            XlsbCellRange.TryParse(sheetSource.Attr("ref"), out var range);
            b.Clear().U8(0).U8(0).U8(sheet is not null ? 0x02 : 0);
            if (sheet is not null) b.WideString(sheet);
            b.Range(range);
        }
        writer.Write(XlsbRecordType.BeginPCDSheetSource, b);
        writer.Write(XlsbRecordType.EndPCDSheetSource);
        writer.Write(XlsbRecordType.EndPCDSource);

        // Fields
        var fields = definition.Element(M("cacheFields"))?.Elements(M("cacheField")).ToList() ?? [];
        writer.Write(XlsbRecordType.BeginPCDFields, b.Clear().I32(fields.Count));
        foreach (var field in fields)
        {
            var caption = field.Attr("caption");
            var propertyName = field.Attr("propertyName");
            var fieldFlags = (field.BoolAttr("serverField") ? 0x0001 : 0)
                             | (field.BoolAttr("uniqueList", true) ? 0 : 0x0002)
                             | (field.BoolAttr("databaseField", true) ? 0x0004 : 0)
                             | (caption is not null ? 0x0008 : 0)
                             | (field.BoolAttr("memberPropertyField") ? 0x0010 : 0)
                             | (propertyName is not null ? 0x0200 : 0);
            b.Clear()
                .U16(fieldFlags)
                .I32(field.IntAttr("numFmtId"))
                .U16(field.IntAttr("sqlType") & 0xFFFF)
                .I32(field.IntAttr("hierarchy"))
                .I32(field.IntAttr("level"))
                .I32(0)
                .WideString(field.Attr("name") ?? string.Empty);
            if (caption is not null) b.WideString(caption);
            if (propertyName is not null) b.WideString(propertyName);
            writer.Write(XlsbRecordType.BeginPCDField, b);
            WriteSharedItems(writer, b, field.Element(M("sharedItems")));
            writer.Write(XlsbRecordType.EndPCDField);
        }
        writer.Write(XlsbRecordType.EndPCDFields);
        writer.Write(XlsbRecordType.EndPivotCacheDef);
        return stream.ToArray();
    }

    private static void WriteSharedItems(XlsbRecordWriter writer, XlsbRecordBuilder b, XElement? shared)
    {
        var items = shared?.Elements().ToList() ?? [];
        var flags = SharedItemFlags(shared);
        var dates = (flags & AtblDate) != 0 && (flags & AtblMixed) == 0;
        var min = dates ? shared?.Attr("minDate") : shared?.Attr("minValue");
        var max = dates ? shared?.Attr("maxDate") : shared?.Attr("maxValue");
        var hasMinMax = ((flags & (AtblNumber | AtblDate)) != 0) && min is not null && max is not null;
        if (hasMinMax) flags |= AtblMinMax;
        b.Clear().U16(flags).I32(items.Count);
        if (hasMinMax)
            b.F64(dates ? DateSerial(min!) : ParseDouble(min!)).F64(dates ? DateSerial(max!) : ParseDouble(max!));
        writer.Write(XlsbRecordType.BeginPCDFAtbl, b);
        foreach (var item in items)
            WriteItem(writer, b, item);
        writer.Write(XlsbRecordType.EndPCDFAtbl);
    }

    internal static int SharedItemFlags(XElement? shared)
    {
        var flags = 0;
        if (shared?.BoolAttr("containsSemiMixedTypes", true) ?? true) flags |= AtblTextEtc;
        if (shared?.BoolAttr("containsNonDate", true) ?? true) flags |= AtblNonDates;
        if (shared?.BoolAttr("containsDate") == true) flags |= AtblDate;
        if (shared?.BoolAttr("containsString", true) ?? true) flags |= AtblText;
        if (shared?.BoolAttr("containsBlank") == true) flags |= AtblBlank;
        if (shared?.BoolAttr("containsMixedTypes") == true) flags |= AtblMixed;
        if (shared?.BoolAttr("containsNumber") == true) flags |= AtblNumber;
        if (shared?.BoolAttr("containsInteger") == true) flags |= AtblInteger;
        if (shared?.BoolAttr("longText") == true) flags |= AtblLongText;
        return flags;
    }

    private static void WriteItem(XlsbRecordWriter writer, XlsbRecordBuilder b, XElement item)
    {
        var v = item.Attr("v");
        switch (item.Name.LocalName)
        {
            case "m":
                writer.Write(XlsbRecordType.PCDIMissing);
                break;
            case "n":
                writer.Write(XlsbRecordType.PCDINumber, b.Clear().F64(ParseDouble(v ?? "0")));
                break;
            case "b":
                writer.Write(XlsbRecordType.PCDIBoolean, b.Clear().U8(v is "1" or "true" ? 1 : 0));
                break;
            case "e":
                writer.Write(XlsbRecordType.PCDIError, b.Clear().U8(ErrorCode(v)));
                break;
            case "s":
                writer.Write(XlsbRecordType.PCDIString, b.Clear().WideString(v ?? string.Empty));
                break;
            case "d":
                writer.Write(XlsbRecordType.PCDIDatetime, WriteDate(b.Clear(), v));
                break;
            default:
                throw new XlsbPivotNotSupportedException($"it has a cache item <{item.Name.LocalName}>");
        }
    }

    /// <summary>The kind of value each field stores in a cache record (BrtPCRRecord, [MS-XLSB] 2.4.735).</summary>
    internal static RecordValueKind RecordKind(XElement? shared)
    {
        if (shared?.Elements().Any() == true)
            return RecordValueKind.Index;
        var flags = SharedItemFlags(shared);
        if ((flags & AtblNumber) != 0 && (flags & AtblDate) == 0)
            return RecordValueKind.Number;
        if ((flags & AtblDate) != 0 && (flags & AtblText) == 0)
            return RecordValueKind.Date;
        return RecordValueKind.Text;
    }

    /// <summary>Writes the records part, or returns null when a value does not fit its field's storage.</summary>
    public static byte[]? WriteRecords(XElement records, XElement definition)
    {
        var kinds = definition.Element(M("cacheFields"))?.Elements(M("cacheField"))
            .Select(f => RecordKind(f.Element(M("sharedItems")))).ToList() ?? [];
        var rows = records.Elements(M("r")).ToList();
        using var stream = new MemoryStream();
        var writer = new XlsbRecordWriter(stream);
        var b = new XlsbRecordBuilder();
        writer.Write(XlsbRecordType.BeginPivotCacheRecords, b.Clear().I32(rows.Count));
        foreach (var row in rows)
        {
            var values = row.Elements().ToList();
            if (values.Count != kinds.Count)
                return null;
            b.Clear();
            for (var i = 0; i < values.Count; i++)
            {
                var value = values[i];
                var v = value.Attr("v");
                switch (kinds[i], value.Name.LocalName)
                {
                    case (RecordValueKind.Index, "x"):
                        b.I32(value.IntAttr("v"));
                        break;
                    case (RecordValueKind.Number, "n"):
                        b.F64(ParseDouble(v ?? "0"));
                        break;
                    case (RecordValueKind.Date, "d"):
                        WriteDate(b, v);
                        break;
                    case (RecordValueKind.Text, "s"):
                        b.WideString(v ?? string.Empty);
                        break;
                    default:
                        return null;
                }
            }
            writer.Write(XlsbRecordType.PCRRecord, b);
        }
        writer.Write(XlsbRecordType.EndPivotCacheRecords);
        return stream.ToArray();
    }

    // ---------------------------------------------------------------- read

    public static XDocument ReadDefinition(byte[] bytes, out string? recordsRelId)
    {
        recordsRelId = null;
        var root = new XElement(M("pivotCacheDefinition"), new XAttribute(XNamespace.Xmlns + "r", Rel.NamespaceName));
        XElement? cacheSource = null, fields = null, field = null, shared = null;
        var itemFlags = 0;
        foreach (var record in XlsbRecordReader.ReadAll(bytes))
        {
            var r = new XlsbPayloadReader(record.Data);
            switch (record.Type)
            {
                case XlsbRecordType.BeginPivotCacheDef:
                {
                    var refreshed = r.U8();
                    var minRefreshable = r.U8();
                    var created = r.U8();
                    var flags1 = r.U8();
                    var ghostMax = r.I32();
                    var refreshedDate = r.F64();
                    var flags2 = r.U8();
                    var count = r.I32();
                    var refreshedBy = (flags2 & 0x01) != 0 ? r.WideString() : null;
                    recordsRelId = (flags2 & 0x02) != 0 ? r.WideString() : null;
                    if (recordsRelId is not null) root.SetAttributeValue(Rel + "id", recordsRelId);
                    if ((flags1 & 0x02) != 0) root.SetAttributeValue("invalid", "1");
                    if ((flags1 & 0x01) == 0) root.SetAttributeValue("saveData", "0");
                    if ((flags1 & 0x04) != 0) root.SetAttributeValue("refreshOnLoad", "1");
                    if ((flags1 & 0x08) != 0) root.SetAttributeValue("optimizeMemory", "1");
                    if ((flags1 & 0x10) == 0) root.SetAttributeValue("enableRefresh", "0");
                    if (refreshedBy is not null) root.SetAttributeValue("refreshedBy", refreshedBy);
                    if (refreshedDate != 0) root.SetAttributeValue("refreshedDate", Num(refreshedDate));
                    if ((flags1 & 0x20) != 0) root.SetAttributeValue("backgroundQuery", "1");
                    if (ghostMax != -1) root.SetAttributeValue("missingItemsLimit", ghostMax);
                    root.SetAttributeValue("createdVersion", created);
                    root.SetAttributeValue("refreshedVersion", refreshed);
                    root.SetAttributeValue("minRefreshableVersion", minRefreshable);
                    if ((flags1 & 0x01) != 0) root.SetAttributeValue("recordCount", count);
                    if ((flags1 & 0x40) != 0) root.SetAttributeValue("upgradeOnRefresh", "1");
                    if ((flags1 & 0x80) != 0) root.SetAttributeValue("tupleCache", "1");
                    if ((flags2 & 0x04) != 0) root.SetAttributeValue("supportSubquery", "1");
                    if ((flags2 & 0x08) != 0) root.SetAttributeValue("supportAdvancedDrill", "1");
                    break;
                }
                case XlsbRecordType.BeginPCDSource:
                {
                    var type = r.I32();
                    var connection = r.I32();
                    if (type != 0)
                        throw new XlsbPivotNotSupportedException("its source is not a worksheet range");
                    cacheSource = new XElement(M("cacheSource"), new XAttribute("type", "worksheet"));
                    if (connection != 0) cacheSource.SetAttributeValue("connectionId", connection);
                    root.Add(cacheSource);
                    break;
                }
                case XlsbRecordType.BeginPCDSheetSource:
                {
                    var isName = r.U8();
                    var builtIn = r.U8();
                    var flags = r.U8();
                    var sheet = (flags & 0x02) != 0 ? r.WideString() : null;
                    if ((flags & 0x01) != 0)
                        throw new XlsbPivotNotSupportedException("its source is in another workbook");
                    var source = new XElement(M("worksheetSource"));
                    if (isName != 0)
                    {
                        var name = r.WideString();
                        source.SetAttributeValue("name", builtIn != 0 ? "_xlnm." + name : name);
                    }
                    else
                    {
                        source.SetAttributeValue("ref", r.Range().ToString());
                    }
                    if (sheet is not null) source.SetAttributeValue("sheet", sheet);
                    cacheSource?.Add(source);
                    break;
                }
                case XlsbRecordType.BeginPCDFields:
                    fields = new XElement(M("cacheFields"), new XAttribute("count", r.I32()));
                    root.Add(fields);
                    break;
                case XlsbRecordType.BeginPCDField:
                {
                    var flags = r.U16();
                    var numFmt = r.I32();
                    var sqlType = r.I16();
                    var hierarchy = r.I32();
                    var level = r.I32();
                    var mappingCount = r.I32();
                    var name = r.WideString();
                    field = new XElement(M("cacheField"), new XAttribute("name", name));
                    if ((flags & 0x0008) != 0) field.SetAttributeValue("caption", r.WideString());
                    if ((flags & 0x0100) != 0)
                        throw new XlsbPivotNotSupportedException("it has calculated fields");
                    if (mappingCount > 0)
                        throw new XlsbPivotNotSupportedException("it has OLAP member property fields");
                    if ((flags & 0x0200) != 0) field.SetAttributeValue("propertyName", r.WideString());
                    if ((flags & 0x0001) != 0) field.SetAttributeValue("serverField", "1");
                    if ((flags & 0x0002) != 0) field.SetAttributeValue("uniqueList", "0");
                    field.SetAttributeValue("numFmtId", numFmt);
                    if (sqlType != 0) field.SetAttributeValue("sqlType", sqlType);
                    if (hierarchy != 0) field.SetAttributeValue("hierarchy", hierarchy);
                    if (level != 0) field.SetAttributeValue("level", level);
                    if ((flags & 0x0004) == 0) field.SetAttributeValue("databaseField", "0");
                    if ((flags & 0x0010) != 0) field.SetAttributeValue("memberPropertyField", "1");
                    fields?.Add(field);
                    break;
                }
                case XlsbRecordType.BeginPCDFAtbl:
                {
                    itemFlags = r.U16();
                    var count = r.I32();
                    shared = new XElement(M("sharedItems"));
                    if ((itemFlags & AtblTextEtc) == 0) shared.SetAttributeValue("containsSemiMixedTypes", "0");
                    if ((itemFlags & AtblNonDates) == 0) shared.SetAttributeValue("containsNonDate", "0");
                    if ((itemFlags & AtblDate) != 0) shared.SetAttributeValue("containsDate", "1");
                    if ((itemFlags & AtblText) == 0) shared.SetAttributeValue("containsString", "0");
                    if ((itemFlags & AtblBlank) != 0) shared.SetAttributeValue("containsBlank", "1");
                    if ((itemFlags & AtblMixed) != 0) shared.SetAttributeValue("containsMixedTypes", "1");
                    if ((itemFlags & AtblNumber) != 0) shared.SetAttributeValue("containsNumber", "1");
                    if ((itemFlags & AtblInteger) != 0) shared.SetAttributeValue("containsInteger", "1");
                    if ((itemFlags & AtblMinMax) != 0 && r.Remaining >= 16)
                    {
                        var min = r.F64();
                        var max = r.F64();
                        if ((itemFlags & AtblDate) != 0 && (itemFlags & AtblMixed) == 0)
                        {
                            shared.SetAttributeValue("minDate", DateText(min));
                            shared.SetAttributeValue("maxDate", DateText(max));
                        }
                        else
                        {
                            shared.SetAttributeValue("minValue", Num(min));
                            shared.SetAttributeValue("maxValue", Num(max));
                        }
                    }
                    if ((itemFlags & AtblLongText) != 0) shared.SetAttributeValue("longText", "1");
                    if (count > 0) shared.SetAttributeValue("count", count);
                    field?.Add(shared);
                    break;
                }
                case XlsbRecordType.EndPCDFAtbl:
                    shared = null;
                    break;
                case XlsbRecordType.BeginPCDFieldGroup:
                    throw new XlsbPivotNotSupportedException("it has grouped fields");
                case XlsbRecordType.PCDIMissing or XlsbRecordType.PCDINumber or XlsbRecordType.PCDIBoolean
                    or XlsbRecordType.PCDIError or XlsbRecordType.PCDIString or XlsbRecordType.PCDIDatetime
                    or XlsbRecordType.PCDIAMissing or XlsbRecordType.PCDIANumber or XlsbRecordType.PCDIABoolean
                    or XlsbRecordType.PCDIAError or XlsbRecordType.PCDIAString or XlsbRecordType.PCDIADatetime:
                    shared?.Add(ReadItem(record.Type, r));
                    break;
                case XlsbRecordType.BeginPCDIRun:
                {
                    var type = r.U16();
                    var count = r.I32();
                    for (var i = 0; i < count; i++)
                    {
                        shared?.Add(type switch
                        {
                            0x0001 => new XElement(M("n"), new XAttribute("v", Num(r.F64()))),
                            0x0002 => new XElement(M("s"), new XAttribute("v", r.WideString())),
                            0x0010 => new XElement(M("e"), new XAttribute("v", ErrorText(r.U8()))),
                            0x0020 => new XElement(M("d"), new XAttribute("v", ReadDate(r))),
                            _ => throw new XlsbPivotNotSupportedException("it has cache items FreeX cannot read"),
                        });
                    }
                    break;
                }
            }
        }
        if (cacheSource is null || fields is null)
            throw new XlsbPivotNotSupportedException("its cache definition is incomplete");
        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root);
    }

    private static XElement ReadItem(int type, XlsbPayloadReader r) => type switch
    {
        XlsbRecordType.PCDIMissing or XlsbRecordType.PCDIAMissing => new XElement(M("m")),
        XlsbRecordType.PCDINumber or XlsbRecordType.PCDIANumber => new XElement(M("n"), new XAttribute("v", Num(r.F64()))),
        XlsbRecordType.PCDIBoolean or XlsbRecordType.PCDIABoolean => new XElement(M("b"), new XAttribute("v", r.U8() != 0 ? "1" : "0")),
        XlsbRecordType.PCDIError or XlsbRecordType.PCDIAError => new XElement(M("e"), new XAttribute("v", ErrorText(r.U8()))),
        XlsbRecordType.PCDIString or XlsbRecordType.PCDIAString => new XElement(M("s"), new XAttribute("v", r.WideString())),
        _ => new XElement(M("d"), new XAttribute("v", ReadDate(r))),
    };

    public static XDocument ReadRecords(byte[] bytes, XElement definition)
    {
        var kinds = definition.Element(M("cacheFields"))?.Elements(M("cacheField"))
            .Select(f => RecordKind(f.Element(M("sharedItems")))).ToList() ?? [];
        var root = new XElement(M("pivotCacheRecords"), new XAttribute(XNamespace.Xmlns + "r", Rel.NamespaceName));
        var count = 0;
        foreach (var record in XlsbRecordReader.ReadAll(bytes))
        {
            var r = new XlsbPayloadReader(record.Data);
            switch (record.Type)
            {
                case XlsbRecordType.PCRRecord:
                {
                    var row = new XElement(M("r"));
                    foreach (var kind in kinds)
                    {
                        row.Add(kind switch
                        {
                            RecordValueKind.Index => new XElement(M("x"), new XAttribute("v", r.I32())),
                            RecordValueKind.Number => new XElement(M("n"), new XAttribute("v", Num(r.F64()))),
                            RecordValueKind.Date => new XElement(M("d"), new XAttribute("v", ReadDate(r))),
                            _ => new XElement(M("s"), new XAttribute("v", r.WideString())),
                        });
                    }
                    root.Add(row);
                    count++;
                    break;
                }
                case XlsbRecordType.PCRRecordDt:
                    throw new XlsbPivotNotSupportedException("its cache records use a layout FreeX cannot read");
            }
        }
        root.SetAttributeValue("count", count);
        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root);
    }

    // ---------------------------------------------------------------- values

    private static double ParseDouble(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : 0;

    private static byte ErrorCode(string? text)
    {
        foreach (var (errorText, code) in Errors)
        {
            if (string.Equals(errorText, text, StringComparison.OrdinalIgnoreCase))
                return code;
        }
        return 0x2A;
    }

    internal static string ErrorText(byte code)
    {
        foreach (var (errorText, errorCode) in Errors)
        {
            if (errorCode == code)
                return errorText;
        }
        return "#N/A";
    }

    private static DateTime ParseDate(string? text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var date)
            ? date
            : new DateTime(1900, 1, 1);

    private static XlsbRecordBuilder WriteDate(XlsbRecordBuilder b, string? text)
    {
        var date = ParseDate(text);
        return b.U16(date.Year).U16(date.Month).U8(date.Day).U8(date.Hour).U8(date.Minute).U8(date.Second);
    }

    private static string ReadDate(XlsbPayloadReader r)
    {
        var year = r.U16();
        var month = r.U16();
        var day = r.U8();
        var hour = r.U8();
        var minute = r.U8();
        var second = r.U8();
        try
        {
            return new DateTime(year, Math.Clamp((int)month, 1, 12), Math.Max(1, (int)day), Math.Min(23, (int)hour), Math.Min(59, (int)minute), Math.Min(59, (int)second))
                .ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException)
        {
            return "1900-01-01T00:00:00";
        }
    }

    private static double DateSerial(string text) => ParseDate(text).ToOADate();

    private static string DateText(double serial)
    {
        try
        {
            return DateTime.FromOADate(serial).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        }
        catch (ArgumentException)
        {
            return "1900-01-01T00:00:00";
        }
    }
}
