using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace FreeX.Core.IO.Xlsb;

/// <summary>
/// The cell metadata part of a workbook (metadata.bin in an .xlsb, metadata.xml in an .xlsx). Excel
/// marks each dynamic-array formula with a cell metadata record of the XLDAPR type: a formula that
/// spills, and one such as LAMBDA(x,x*2)(3) that fills one cell. Without it Excel reads the formula
/// as a Ctrl+Shift+Enter array. Value metadata (XLRICHVALUE) points a cell at a rich value in the
/// rich data parts, which both formats keep as XML: the real error of a cell cached as #VALUE!
/// (#SPILL!, #CONNECT!...) and a picture in a cell. A part with only those two types is carried
/// between the formats whole (<see cref="ToXml"/>, <see cref="ToBinary"/>); one with any other type,
/// only its dynamic-array records.
/// </summary>
internal static class XlsbCellMetadata
{
    public const string XmlContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheetMetadata+xml";
    public const string BinaryContentType = "application/vnd.ms-excel.sheetMetadata";

    private const string DynamicArrayType = "XLDAPR";
    private const string RichValueType = "XLRICHVALUE";

    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace DynamicArrayNs = "http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray";
    private static readonly XNamespace RichDataNs = "http://schemas.microsoft.com/office/spreadsheetml/2017/richdata";
    private const string DynamicArrayUri = "{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}";
    private const string RichValueUri = "{3e2802c4-a4d2-4d8b-9148-e3be6c30e623}";
    private const int BeginRichValueBlock = 0x138A, RichValueBlock = 0x138B;

    // The two types this converts, with the flags Excel writes for each in metadata.bin and the
    // attributes it writes in metadata.xml.
    private static readonly string[] CommonTypeAttributes =
        ["copy", "pasteAll", "pasteValues", "merge", "splitFirst", "rowColShift", "clearFormats", "clearComments", "assign", "coerce"];

    private static (uint Flags, string[] Attributes)? KnownType(string name) => name switch
    {
        DynamicArrayType => (0xD86AC0B0, [.. CommonTypeAttributes, "cellMeta"]),
        RichValueType => (0x986AC0B0, CommonTypeAttributes),
        _ => null,
    };

    private const int BeginMetadata = 0x014C, EndMetadata = 0x014D;
    private const int BeginTypes = 0x014E, TypeInfo = 0x014F, EndTypes = 0x0150;
    private const int BeginCellMetadata = 0x0151, EndCellMetadata = 0x0152;
    private const int BeginFutureMetadata = 0x0153, EndFutureMetadata = 0x0154;
    private const int BeginFutureRecord = 0x0034, EndFutureRecord = 0x0035;
    private const int FrtBegin = 0x0023, FrtEnd = 0x0024;
    private const int BeginDynamicArray = 0x1000, DynamicArrayProperties = 0x1001;
    private const int MetadataBlock = 0x0033;

    /// <summary>The metadata part Excel writes for dynamic-array formulas, as .xlsx XML.</summary>
    public const string DynamicArrayXml =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
        "<metadata xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:xda=\"http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray\">" +
        "<metadataTypes count=\"1\"><metadataType name=\"XLDAPR\" minSupportedVersion=\"120000\" copy=\"1\" pasteAll=\"1\" pasteValues=\"1\" merge=\"1\" splitFirst=\"1\" rowColShift=\"1\" clearFormats=\"1\" clearComments=\"1\" assign=\"1\" coerce=\"1\" cellMeta=\"1\"/></metadataTypes>" +
        "<futureMetadata name=\"XLDAPR\" count=\"1\"><bk><extLst><ext uri=\"{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}\"><xda:dynamicArrayProperties fDynamic=\"1\" fCollapsed=\"0\"/></ext></extLst></bk></futureMetadata>" +
        "<cellMetadata count=\"1\"><bk><rc t=\"1\" v=\"0\"/></bk></cellMetadata></metadata>";

    /// <summary>
    /// The cell metadata records of an .xlsb metadata.bin (1-based, as BrtCellMeta counts them) that
    /// mark dynamic-array formulas.
    /// </summary>
    public static HashSet<int> DynamicArrayIndexes(byte[] bytes)
    {
        var result = new HashSet<int>();
        var types = new List<string>();
        var inCellMetadata = false;
        var cellIndex = 0;
        try
        {
            foreach (var record in XlsbRecordReader.ReadAll(bytes))
            {
                var span = record.Data.Span;
                switch (record.Type)
                {
                    case TypeInfo when span.Length >= 12:
                        // Flags (4 bytes) and the lowest version that reads it (4), then the name.
                        var length = BinaryPrimitives.ReadInt32LittleEndian(span[8..]);
                        if (length < 0 || 12 + length * 2L > span.Length)
                            return [];
                        types.Add(Encoding.Unicode.GetString(span.Slice(12, length * 2)));
                        break;
                    case BeginCellMetadata when span.Length >= 8:
                        // The record count, then 1 for cell metadata and 0 for value metadata.
                        inCellMetadata = BinaryPrimitives.ReadInt32LittleEndian(span[4..]) != 0;
                        break;
                    case EndCellMetadata:
                        inCellMetadata = false;
                        break;
                    case MetadataBlock when inCellMetadata && span.Length >= 12:
                        // The count of entries, then each entry's type (1-based) and value index.
                        cellIndex++;
                        var type = BinaryPrimitives.ReadInt32LittleEndian(span[4..]);
                        if (type >= 1 && type <= types.Count && types[type - 1] == DynamicArrayType)
                            result.Add(cellIndex);
                        break;
                }
            }
        }
        catch (InvalidDataException)
        {
            return []; // A damaged part: its formulas are read as fixed arrays, as before.
        }
        return result;
    }

    /// <summary>The cell metadata indexes (cm) of an .xlsx metadata.xml that mark dynamic-array formulas.</summary>
    public static HashSet<int> DynamicArrayIndexes(XDocument? metadata)
    {
        var result = new HashSet<int>();
        var root = metadata?.Root;
        if (root is null)
            return result;
        var ns = root.Name.Namespace;
        var types = root.Element(ns + "metadataTypes")?.Elements(ns + "metadataType")
            .Select(type => (string?)type.Attribute("name")).ToList() ?? [];
        var index = 0;
        foreach (var block in root.Element(ns + "cellMetadata")?.Elements(ns + "bk") ?? [])
        {
            index++;
            if (block.Element(ns + "rc") is { } entry &&
                int.TryParse((string?)entry.Attribute("t"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var type) &&
                type >= 1 && type <= types.Count && types[type - 1] == DynamicArrayType)
                result.Add(index);
        }
        return result;
    }

    /// <summary>
    /// An .xlsb metadata.bin as the .xlsx metadata.xml Excel writes for it; null when it has a type
    /// other than dynamic arrays and rich values, or cannot be read.
    /// </summary>
    public static XDocument? ToXml(byte[] bytes)
    {
        var types = new List<string>();
        var future = new List<XElement>();
        XElement? currentFuture = null;
        string? currentFutureType = null;
        var cellBlocks = new List<XElement>();
        var valueBlocks = new List<XElement>();
        List<XElement>? currentBlocks = null;
        XElement? pendingBlock = null;
        try
        {
            foreach (var record in XlsbRecordReader.ReadAll(bytes))
            {
                var span = record.Data.Span;
                switch (record.Type)
                {
                    case TypeInfo:
                        if (span.Length < 12)
                            return null;
                        var length = BinaryPrimitives.ReadInt32LittleEndian(span[8..]);
                        if (length < 0 || 12 + length * 2L > span.Length)
                            return null;
                        var name = Encoding.Unicode.GetString(span.Slice(12, length * 2));
                        if (KnownType(name) is null)
                            return null;
                        types.Add(name);
                        break;
                    case BeginFutureMetadata:
                        if (span.Length < 8)
                            return null;
                        var futureLength = BinaryPrimitives.ReadInt32LittleEndian(span[4..]);
                        if (futureLength < 0 || 8 + futureLength * 2L > span.Length)
                            return null;
                        currentFutureType = Encoding.Unicode.GetString(span.Slice(8, futureLength * 2));
                        if (KnownType(currentFutureType) is null)
                            return null;
                        currentFuture = new XElement(MainNs + "futureMetadata", new XAttribute("name", currentFutureType));
                        future.Add(currentFuture);
                        break;
                    case EndFutureMetadata:
                        currentFuture?.SetAttributeValue("count", currentFuture.Elements().Count());
                        currentFuture = null;
                        break;
                    case DynamicArrayProperties when currentFuture is not null && currentFutureType == DynamicArrayType:
                        var arrayFlags = span.Length > 0 ? span[0] : 0;
                        currentFuture.Add(FutureBlock(DynamicArrayUri, new XElement(DynamicArrayNs + "dynamicArrayProperties",
                            new XAttribute("fDynamic", (arrayFlags & 1) != 0 ? "1" : "0"),
                            new XAttribute("fCollapsed", (arrayFlags & 2) != 0 ? "1" : "0"))));
                        break;
                    case RichValueBlock when currentFuture is not null && currentFutureType == RichValueType:
                        if (span.Length < 8)
                            return null;
                        currentFuture.Add(FutureBlock(RichValueUri, new XElement(RichDataNs + "rvb",
                            new XAttribute("i", BinaryPrimitives.ReadInt32LittleEndian(span[4..])))));
                        break;
                    case BeginCellMetadata:
                        if (span.Length < 8)
                            return null;
                        currentBlocks = BinaryPrimitives.ReadInt32LittleEndian(span[4..]) != 0 ? cellBlocks : valueBlocks;
                        break;
                    case EndCellMetadata:
                        currentBlocks = null;
                        break;
                    case MetadataBlock when currentBlocks is not null:
                        if (span.Length < 4)
                            return null;
                        var count = BinaryPrimitives.ReadInt32LittleEndian(span);
                        if (count < 0 || 4 + count * 8L > span.Length)
                            return null;
                        pendingBlock = new XElement(MainNs + "bk");
                        for (var i = 0; i < count; i++)
                        {
                            pendingBlock.Add(new XElement(MainNs + "rc",
                                new XAttribute("t", BinaryPrimitives.ReadInt32LittleEndian(span[(4 + i * 8)..])),
                                new XAttribute("v", BinaryPrimitives.ReadInt32LittleEndian(span[(8 + i * 8)..]))));
                        }
                        currentBlocks.Add(pendingBlock);
                        break;
                }
            }
        }
        catch (InvalidDataException)
        {
            return null; // A damaged part: only its dynamic arrays are read, as before.
        }

        if (types.Count == 0)
            return null;
        var root = new XElement(MainNs + "metadata",
            new XAttribute(XNamespace.Xmlns + "xlrd", RichDataNs),
            new XAttribute(XNamespace.Xmlns + "xda", DynamicArrayNs),
            new XElement(MainNs + "metadataTypes", new XAttribute("count", types.Count),
                types.Select(type => new XElement(MainNs + "metadataType",
                    new XAttribute("name", type), new XAttribute("minSupportedVersion", "120000"),
                    KnownType(type)!.Value.Attributes.Select(attribute => new XAttribute(attribute, "1"))))),
            future);
        if (cellBlocks.Count > 0)
            root.Add(new XElement(MainNs + "cellMetadata", new XAttribute("count", cellBlocks.Count), cellBlocks));
        if (valueBlocks.Count > 0)
            root.Add(new XElement(MainNs + "valueMetadata", new XAttribute("count", valueBlocks.Count), valueBlocks));
        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root);
    }

    private static XElement FutureBlock(string uri, XElement content) =>
        new(MainNs + "bk", new XElement(MainNs + "extLst", new XElement(MainNs + "ext", new XAttribute("uri", uri), content)));

    /// <summary>
    /// An .xlsx metadata.xml as the metadata.bin Excel writes for it; null when it has a type other
    /// than dynamic arrays and rich values, or a record this does not know.
    /// </summary>
    public static byte[]? ToBinary(XDocument? metadata)
    {
        var root = metadata?.Root;
        if (root is null)
            return null;
        var ns = root.Name.Namespace;
        var types = root.Element(ns + "metadataTypes")?.Elements(ns + "metadataType").Select(type => (string?)type.Attribute("name") ?? "").ToList() ?? [];
        if (types.Count == 0 || types.Any(type => KnownType(type) is null))
            return null;

        using var stream = new MemoryStream();
        var writer = new XlsbRecordWriter(stream);
        writer.Write(BeginMetadata);
        writer.Write(BeginTypes, new XlsbRecordBuilder().I32(types.Count));
        foreach (var type in types)
            writer.Write(TypeInfo, new XlsbRecordBuilder().U32(KnownType(type)!.Value.Flags).I32(120000).WideString(type));
        writer.Write(EndTypes);

        // Excel refuses an .xlsb whose cells point at any XLDAPR block but the first, so the
        // dynamic-array blocks are written as the single one Excel itself writes (fDynamic, not
        // collapsed), and every cell entry of that type points at it. Older FreeX .xlsx saves
        // marked a 1x1 dynamic array with a second, collapsed block.
        var dynamicArrayTypeIndex = types.IndexOf(DynamicArrayType) + 1;
        foreach (var future in root.Elements(ns + "futureMetadata"))
        {
            var name = (string?)future.Attribute("name") ?? "";
            if (KnownType(name) is null)
                return null;
            var blocks = future.Elements(ns + "bk").ToList();
            if (name == DynamicArrayType && blocks.Count > 1)
                blocks = [blocks[0]];
            writer.Write(BeginFutureMetadata, new XlsbRecordBuilder().I32(blocks.Count).WideString(name));
            foreach (var block in blocks)
            {
                writer.Write(BeginFutureRecord);
                if (name == DynamicArrayType)
                {
                    var properties = block.Descendants(DynamicArrayNs + "dynamicArrayProperties").FirstOrDefault();
                    var flags = IsOn(properties?.Attribute("fDynamic")) ? 1 : 0;
                    writer.Write(FrtBegin, new XlsbRecordBuilder().U16(2).U16(2));
                    writer.Write(BeginDynamicArray);
                    writer.Write(DynamicArrayProperties, new XlsbRecordBuilder().U16(flags));
                }
                else
                {
                    if (!int.TryParse((string?)block.Descendants(RichDataNs + "rvb").FirstOrDefault()?.Attribute("i"),
                            NumberStyles.Integer, CultureInfo.InvariantCulture, out var richValue))
                    {
                        return null;
                    }
                    writer.Write(FrtBegin, new XlsbRecordBuilder().U16(1).U16(2));
                    writer.Write(BeginRichValueBlock);
                    writer.Write(RichValueBlock, new XlsbRecordBuilder().I32(0).I32(richValue));
                }
                writer.Write(FrtEnd);
                writer.Write(EndFutureRecord);
            }
            writer.Write(EndFutureMetadata);
        }

        foreach (var (element, isCell) in new[] { ("cellMetadata", 1), ("valueMetadata", 0) })
        {
            var blocks = root.Element(ns + element)?.Elements(ns + "bk").ToList();
            if (blocks is null || blocks.Count == 0)
                continue;
            writer.Write(BeginCellMetadata, new XlsbRecordBuilder().I32(blocks.Count).I32(isCell));
            foreach (var block in blocks)
            {
                var entries = block.Elements(ns + "rc").ToList();
                var payload = new XlsbRecordBuilder().I32(entries.Count);
                foreach (var entry in entries)
                {
                    if (!int.TryParse((string?)entry.Attribute("t"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var t) ||
                        !int.TryParse((string?)entry.Attribute("v"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                    {
                        return null;
                    }
                    payload.I32(t).I32(isCell == 1 && t == dynamicArrayTypeIndex ? 0 : v);
                }
                writer.Write(MetadataBlock, payload);
            }
            writer.Write(EndCellMetadata);
        }

        writer.Write(EndMetadata);
        return stream.ToArray();
    }

    private static bool IsOn(XAttribute? attribute) => (string?)attribute is "1" or "true";

    /// <summary>The metadata.bin Excel writes for dynamic-array formulas: one XLDAPR record.</summary>
    public static byte[] WriteDynamicArray()
    {
        using var stream = new MemoryStream();
        var writer = new XlsbRecordWriter(stream);
        writer.Write(BeginMetadata);
        writer.Write(BeginTypes, new XlsbRecordBuilder().I32(1));
        // The type's flags as Excel writes them for XLDAPR (copy, paste, merge, ... and cellMeta),
        // and 120000, the lowest version that reads it.
        writer.Write(TypeInfo, new XlsbRecordBuilder().U32(0xD86AC0B0).I32(120000).WideString(DynamicArrayType));
        writer.Write(EndTypes);
        writer.Write(BeginFutureMetadata, new XlsbRecordBuilder().I32(1).WideString(DynamicArrayType));
        writer.Write(BeginFutureRecord);
        writer.Write(FrtBegin, new XlsbRecordBuilder().U16(2).U16(2));
        writer.Write(BeginDynamicArray);
        writer.Write(DynamicArrayProperties, new XlsbRecordBuilder().U16(1)); // fDynamic, not collapsed
        writer.Write(FrtEnd);
        writer.Write(EndFutureRecord);
        writer.Write(EndFutureMetadata);
        writer.Write(BeginCellMetadata, new XlsbRecordBuilder().I32(1).I32(1));
        writer.Write(MetadataBlock, new XlsbRecordBuilder().I32(1).I32(1).I32(0));
        writer.Write(EndCellMetadata);
        writer.Write(EndMetadata);
        return stream.ToArray();
    }
}
