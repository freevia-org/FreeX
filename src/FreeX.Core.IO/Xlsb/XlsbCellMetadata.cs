using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace FreeX.Core.IO.Xlsb;

/// <summary>
/// The cell metadata part of a workbook (metadata.bin in an .xlsb, metadata.xml in an .xlsx). Excel
/// marks each dynamic-array formula with a cell metadata record of the XLDAPR type: a formula that
/// spills, and one such as LAMBDA(x,x*2)(3) that fills one cell. Without it Excel reads the formula
/// as a Ctrl+Shift+Enter array. Only that record is carried between the formats; value metadata
/// (the #SPILL! details and pictures in cells) is left to the other parts that handle it.
/// </summary>
internal static class XlsbCellMetadata
{
    public const string XmlContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheetMetadata+xml";
    public const string BinaryContentType = "application/vnd.ms-excel.sheetMetadata";

    private const string DynamicArrayType = "XLDAPR";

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
