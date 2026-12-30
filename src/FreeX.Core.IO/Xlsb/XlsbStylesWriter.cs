using System.Globalization;
using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>Converts a SpreadsheetML stylesheet (styles.xml) into the BIFF12 styles part (styles.bin).</summary>
internal sealed class XlsbStylesWriter
{
    private readonly XElement? _root;
    private readonly List<byte[]> _fonts = [];
    private readonly Dictionary<string, int> _fontIndexByKey = new(StringComparer.Ordinal);

    public XlsbStylesWriter(XDocument? styles)
    {
        _root = styles?.Root;
        foreach (var font in _root?.Element(M("fonts"))?.Elements(M("font")) ?? [])
            _fonts.Add(BuildFont(font));
        if (_fonts.Count == 0)
            _fonts.Add(BuildFont(new XElement(M("font"), new XElement(M("sz"), new XAttribute("val", "11")), new XElement(M("name"), new XAttribute("val", "Calibri")))));
        for (var i = 0; i < _fonts.Count; i++)
            _fontIndexByKey.TryAdd(Convert.ToBase64String(_fonts[i]), i);
    }

    /// <summary>Index of a font for a rich-text run's properties, adding it to the font table if needed.</summary>
    public int GetRunFontIndex(XElement? runProperties)
    {
        if (runProperties is null)
            return 0;
        // Run properties use rFont instead of name.
        var font = new XElement(M("font"));
        foreach (var child in runProperties.Elements())
        {
            var copy = new XElement(child);
            if (child.Name == M("rFont"))
                copy.Name = M("name");
            font.Add(copy);
        }
        var bytes = BuildFont(font);
        var key = Convert.ToBase64String(bytes);
        if (_fontIndexByKey.TryGetValue(key, out var index))
            return index;
        _fonts.Add(bytes);
        _fontIndexByKey[key] = _fonts.Count - 1;
        return _fonts.Count - 1;
    }

    public byte[] Write()
    {
        using var stream = new MemoryStream();
        var writer = new XlsbRecordWriter(stream);
        var b = new XlsbRecordBuilder();
        writer.Write(XlsbRecordType.BeginStyleSheet);

        var numFmts = _root?.Element(M("numFmts"))?.Elements(M("numFmt"))
            .Where(f => f.IntAttr("numFmtId") >= 0 && !string.IsNullOrEmpty(f.Attr("formatCode")))
            .ToList() ?? [];
        if (numFmts.Count > 0)
        {
            writer.Write(XlsbRecordType.BeginFmts, b.Clear().I32(numFmts.Count));
            foreach (var fmt in numFmts)
                writer.Write(XlsbRecordType.Fmt, b.Clear().U16(fmt.IntAttr("numFmtId")).WideString(fmt.Attr("formatCode")));
            writer.Write(XlsbRecordType.EndFmts);
        }

        writer.Write(XlsbRecordType.BeginFonts, b.Clear().I32(_fonts.Count));
        foreach (var font in _fonts)
            writer.Write(XlsbRecordType.Font, font);
        writer.Write(XlsbRecordType.EndFonts);

        var fills = _root?.Element(M("fills"))?.Elements(M("fill")).ToList() ?? [];
        if (fills.Count == 0)
        {
            fills.Add(new XElement(M("fill"), new XElement(M("patternFill"), new XAttribute("patternType", "none"))));
            fills.Add(new XElement(M("fill"), new XElement(M("patternFill"), new XAttribute("patternType", "gray125"))));
        }
        writer.Write(XlsbRecordType.BeginFills, b.Clear().I32(fills.Count));
        foreach (var fill in fills)
            writer.Write(XlsbRecordType.Fill, BuildFill(fill));
        writer.Write(XlsbRecordType.EndFills);

        var borders = _root?.Element(M("borders"))?.Elements(M("border")).ToList() ?? [];
        if (borders.Count == 0)
            borders.Add(new XElement(M("border")));
        writer.Write(XlsbRecordType.BeginBorders, b.Clear().I32(borders.Count));
        foreach (var border in borders)
            writer.Write(XlsbRecordType.Border, BuildBorder(border));
        writer.Write(XlsbRecordType.EndBorders);

        var styleXfs = _root?.Element(M("cellStyleXfs"))?.Elements(M("xf")).ToList() ?? [];
        if (styleXfs.Count == 0)
            styleXfs.Add(new XElement(M("xf")));
        writer.Write(XlsbRecordType.BeginCellStyleXfs, b.Clear().I32(styleXfs.Count));
        foreach (var xf in styleXfs)
            writer.Write(XlsbRecordType.Xf, BuildXf(xf, isCellXf: false, index: 0));
        writer.Write(XlsbRecordType.EndCellStyleXfs);

        var cellXfs = _root?.Element(M("cellXfs"))?.Elements(M("xf")).ToList() ?? [];
        if (cellXfs.Count == 0)
            cellXfs.Add(new XElement(M("xf"), new XAttribute("xfId", "0")));
        writer.Write(XlsbRecordType.BeginCellXfs, b.Clear().I32(cellXfs.Count));
        for (var i = 0; i < cellXfs.Count; i++)
            writer.Write(XlsbRecordType.Xf, BuildXf(cellXfs[i], isCellXf: true, index: i));
        writer.Write(XlsbRecordType.EndCellXfs);

        var cellStyles = _root?.Element(M("cellStyles"))?.Elements(M("cellStyle")).ToList() ?? [];
        if (cellStyles.Count == 0)
            cellStyles.Add(new XElement(M("cellStyle"), new XAttribute("name", "Normal"), new XAttribute("xfId", "0"), new XAttribute("builtinId", "0")));
        writer.Write(XlsbRecordType.BeginStyles, b.Clear().I32(cellStyles.Count));
        foreach (var style in cellStyles)
        {
            var builtIn = style.Attribute("builtinId") is not null;
            var flags = (builtIn ? 0x1 : 0) | (style.BoolAttr("hidden") ? 0x2 : 0) | (style.BoolAttr("customBuiltin") ? 0x4 : 0);
            writer.Write(XlsbRecordType.Style, b.Clear()
                .I32(style.IntAttr("xfId"))
                .U16(flags)
                .U8(builtIn ? style.IntAttr("builtinId") : 0xFF)
                .U8(style.Attribute("iLevel") is null ? (builtIn ? 0 : 0xFF) : style.IntAttr("iLevel"))
                .WideString(style.Attr("name") ?? string.Empty));
        }
        writer.Write(XlsbRecordType.EndStyles);

        var dxfs = _root?.Element(M("dxfs"))?.Elements(M("dxf")).ToList() ?? [];
        writer.Write(XlsbRecordType.BeginDxfs, b.Clear().I32(dxfs.Count));
        foreach (var dxf in dxfs)
            writer.Write(XlsbRecordType.Dxf, BuildDxf(dxf));
        writer.Write(XlsbRecordType.EndDxfs);

        var tableStyles = _root?.Element(M("tableStyles"));
        var customTableStyles = tableStyles?.Elements(M("tableStyle"))
            .Where(style => !string.IsNullOrEmpty(style.Attr("name")))
            .ToList() ?? [];
        writer.Write(XlsbRecordType.BeginTableStyles, b.Clear()
            .I32(customTableStyles.Count)
            .WideString(tableStyles?.Attr("defaultTableStyle") ?? "TableStyleMedium2")
            .WideString(tableStyles?.Attr("defaultPivotStyle") ?? "PivotStyleLight16"));
        foreach (var style in customTableStyles)
        {
            var elements = style.Elements(M("tableStyleElement"))
                .Select(element => (Element: element, Type: XlsbTableStyles.ElementType(element.Attr("type"))))
                .Where(entry => entry.Type >= 0)
                .ToList();
            var flags = (style.Attr("pivot") is "0" or "false" ? 0 : XlsbTableStyles.IsPivotFlag) |
                        (style.Attr("table") is "0" or "false" ? 0 : XlsbTableStyles.IsTableFlag);
            writer.Write(XlsbRecordType.BeginTableStyle, b.Clear()
                .U16(flags)
                .I32(elements.Count)
                .WideString(style.Attr("name")));
            foreach (var (element, type) in elements)
            {
                writer.Write(XlsbRecordType.TableStyleElement, b.Clear()
                    .I32(type)
                    .I32(int.TryParse(element.Attr("size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) && size > 0 ? size : 1)
                    .I32(int.TryParse(element.Attr("dxfId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var dxfId) ? dxfId : -1));
            }

            writer.Write(XlsbRecordType.EndTableStyle);
        }

        writer.Write(XlsbRecordType.EndTableStyles);

        var indexedColors = _root?.Element(M("colors"))?.Element(M("indexedColors"))?.Elements(M("rgbColor")).ToList();
        if (indexedColors is { Count: > 0 })
        {
            writer.Write(XlsbRecordType.BeginColorPalette);
            writer.Write(XlsbRecordType.BeginIndexedColors);
            foreach (var color in indexedColors)
            {
                var argb = Convert.ToUInt32(color.Attr("rgb") ?? "FF000000", 16);
                writer.Write(XlsbRecordType.IndexedColor, b.Clear().U8((int)(argb >> 16)).U8((int)(argb >> 8)).U8((int)argb).U8(0xFF));
            }
            writer.Write(XlsbRecordType.EndIndexedColors);
            writer.Write(XlsbRecordType.EndColorPalette);
        }

        writer.Write(XlsbRecordType.EndStyleSheet);
        return stream.ToArray();
    }

    internal static byte[] BuildFont(XElement font)
    {
        var b = new XlsbRecordBuilder();
        var size = font.Element(M("sz"))?.DoubleAttr("val", 11) ?? 11;
        var flags = 0;
        if (IsOn(font, "i")) flags |= 0x02;
        if (IsOn(font, "strike")) flags |= 0x08;
        if (IsOn(font, "outline")) flags |= 0x10;
        if (IsOn(font, "shadow")) flags |= 0x20;
        if (IsOn(font, "condense")) flags |= 0x40;
        if (IsOn(font, "extend")) flags |= 0x80;

        var underline = font.Element(M("u")) is { } u
            ? (u.Attr("val") ?? "single") switch
            {
                "single" => 0x01,
                "double" => 0x02,
                "singleAccounting" => 0x21,
                "doubleAccounting" => 0x22,
                _ => 0x00,
            }
            : 0x00;
        var escapement = font.Element(M("vertAlign"))?.Attr("val") switch
        {
            "superscript" => 1,
            "subscript" => 2,
            _ => 0,
        };
        var scheme = font.Element(M("scheme"))?.Attr("val") switch
        {
            "major" => 1,
            "minor" => 2,
            _ => 0,
        };

        b.U16((int)Math.Round(size * 20))
            .U16(flags)
            .U16(IsOn(font, "b") ? 700 : 400)
            .U16(escapement)
            .U8(underline)
            .U8(font.Element(M("family"))?.IntAttr("val") ?? 0)
            .U8(font.Element(M("charset"))?.IntAttr("val") ?? 0)
            .U8(0);
        WriteColor(b, font.Element(M("color")), autoIndex: 0x40);
        b.U8(scheme).WideString(font.Element(M("name"))?.Attr("val") ?? "Calibri");
        return b.ToArray();
    }

    private static bool IsOn(XElement font, string name) =>
        font.Element(M(name)) is { } element && element.BoolAttr("val", true);

    internal static readonly string[] PatternNames =
    [
        "none", "solid", "mediumGray", "darkGray", "lightGray", "darkHorizontal", "darkVertical", "darkDown",
        "darkUp", "darkGrid", "darkTrellis", "lightHorizontal", "lightVertical", "lightDown", "lightUp",
        "lightGrid", "lightTrellis", "gray125", "gray0625",
    ];

    private static byte[] BuildFill(XElement fill)
    {
        var b = new XlsbRecordBuilder();
        var gradient = fill.Element(M("gradientFill"));
        if (gradient is not null)
        {
            b.I32(40);
            WriteColor(b, null, 0x40);
            WriteColor(b, null, 0x41);
            var stops = gradient.Elements(M("stop")).ToList();
            b.I32(gradient.Attr("type") == "path" ? 1 : 0)
                .F64(gradient.DoubleAttr("degree"))
                .F64(gradient.DoubleAttr("left"))
                .F64(gradient.DoubleAttr("right"))
                .F64(gradient.DoubleAttr("top"))
                .F64(gradient.DoubleAttr("bottom"))
                .I32(stops.Count);
            foreach (var stop in stops)
            {
                WriteColor(b, stop.Element(M("color")));
                b.F64(stop.DoubleAttr("position"));
            }
            return b.ToArray();
        }

        var pattern = fill.Element(M("patternFill"));
        var type = pattern?.Attr("patternType");
        var index = type is null
            ? (pattern?.Element(M("fgColor")) is not null ? 1 : 0)
            : Math.Max(0, Array.IndexOf(PatternNames, type));
        b.I32(index);
        WriteColor(b, pattern?.Element(M("fgColor")), 0x40);
        WriteColor(b, pattern?.Element(M("bgColor")), 0x41);
        b.I32(0).F64(0).F64(0).F64(0).F64(0).F64(0).I32(0);
        return b.ToArray();
    }

    internal static readonly string[] BorderStyleNames =
    [
        "none", "thin", "medium", "dashed", "dotted", "thick", "double", "hair", "mediumDashed", "dashDot",
        "mediumDashDot", "dashDotDot", "mediumDashDotDot", "slantDashDot",
    ];

    private static byte[] BuildBorder(XElement border)
    {
        var b = new XlsbRecordBuilder();
        var flags = (border.BoolAttr("diagonalDown") ? 0x01 : 0) | (border.BoolAttr("diagonalUp") ? 0x02 : 0);
        b.U8(flags);
        foreach (var side in new[] { "top", "bottom", "left", "right", "diagonal" })
        {
            var element = border.Element(M(side)) ?? side switch
            {
                "left" => border.Element(M("start")),
                "right" => border.Element(M("end")),
                _ => null,
            };
            var style = Math.Max(0, Array.IndexOf(BorderStyleNames, element?.Attr("style") ?? "none"));
            b.U16(style);
            WriteColor(b, element?.Element(M("color")), 0x40);
        }
        return b.ToArray();
    }

    internal static readonly string[] HorizontalNames =
        ["general", "left", "center", "right", "fill", "justify", "centerContinuous", "distributed"];

    internal static readonly string[] VerticalNames = ["top", "center", "bottom", "justify", "distributed"];

    private static byte[] BuildXf(XElement xf, bool isCellXf, int index)
    {
        var alignment = xf.Element(M("alignment"));
        var protection = xf.Element(M("protection"));

        var flags = 0u;
        flags |= (uint)(alignment?.IntAttr("textRotation") ?? 0) & 0xFF;
        flags |= ((uint)(alignment?.IntAttr("indent") ?? 0) & 0xFF) << 8;
        var horizontal = Math.Max(0, Array.IndexOf(HorizontalNames, alignment?.Attr("horizontal") ?? "general"));
        var vertical = alignment?.Attr("vertical") is { } v ? Math.Max(0, Array.IndexOf(VerticalNames, v)) : 2;
        flags |= (uint)(horizontal & 0x7) << 16;
        flags |= (uint)(vertical & 0x7) << 19;
        if (alignment?.BoolAttr("wrapText") == true) flags |= 0x00400000;
        if (alignment?.BoolAttr("justifyLastLine") == true) flags |= 0x00800000;
        if (alignment?.BoolAttr("shrinkToFit") == true) flags |= 0x01000000;
        flags |= (uint)((alignment?.IntAttr("readingOrder") ?? 0) & 0x3) << 26;
        if (protection?.BoolAttr("locked", true) ?? true) flags |= 0x10000000;
        if (protection?.BoolAttr("hidden") == true) flags |= 0x20000000;
        if (xf.BoolAttr("quotePrefix")) flags |= 0x80000000;

        // xfGrbitAtr: for a cell xf a set bit means "this xf overrides the style"; for a style xf a
        // set bit means the attribute group is NOT part of the style.
        var used = 0;
        bool Applies(string attribute)
        {
            var defaultValue = !isCellXf || index != 0;
            return xf.BoolAttr(attribute, defaultValue);
        }
        if (Applies("applyNumberFormat")) used |= 0x01;
        if (Applies("applyFont")) used |= 0x02;
        if (Applies("applyAlignment")) used |= 0x04;
        if (Applies("applyBorder")) used |= 0x08;
        if (Applies("applyFill")) used |= 0x10;
        if (Applies("applyProtection")) used |= 0x20;
        var grbit = isCellXf ? used : (~used & 0x3F);

        var b = new XlsbRecordBuilder();
        b.U16(isCellXf ? xf.IntAttr("xfId") : 0xFFFF)
            .U16(xf.IntAttr("numFmtId"))
            .U16(xf.IntAttr("fontId"))
            .U16(xf.IntAttr("fillId"))
            .U16(xf.IntAttr("borderId"))
            .U32(flags)
            .U16(grbit);
        return b.ToArray();
    }

    private static readonly string[] DxfBorderSides = ["top", "bottom", "left", "right", "diagonal", "vertical", "horizontal"];

    private static byte[] BuildDxf(XElement dxf)
    {
        var props = new List<(int Type, byte[] Data)>();
        var p = new XlsbRecordBuilder();

        void Add(int type, Action<XlsbRecordBuilder> write)
        {
            p.Clear();
            write(p);
            props.Add((type, p.ToArray()));
        }

        if (dxf.Element(M("fill")) is { } fill)
        {
            if (fill.Element(M("patternFill")) is { } pattern)
            {
                if (pattern.Attr("patternType") is { } type)
                    Add(0x00, x => x.U8(Math.Max(0, Array.IndexOf(PatternNames, type))));
                if (pattern.Element(M("fgColor")) is { } fg)
                    Add(0x01, x => WriteColor(x, fg));
                if (pattern.Element(M("bgColor")) is { } bg)
                    Add(0x02, x => WriteColor(x, bg));
            }
        }

        if (dxf.Element(M("font")) is { } font)
        {
            if (font.Element(M("color")) is { } color)
                Add(0x05, x => WriteColor(x, color));
            if (font.Element(M("name"))?.Attr("val") is { } name)
                Add(0x18, x => x.ShortString(name));
            if (font.Element(M("b")) is { } bold)
                Add(0x19, x => x.U16(bold.BoolAttr("val", true) ? 700 : 400));
            if (font.Element(M("u")) is { } u)
            {
                var value = (u.Attr("val") ?? "single") switch
                {
                    "single" => 1, "double" => 2, "singleAccounting" => 0x21, "doubleAccounting" => 0x22, _ => 0,
                };
                Add(0x1A, x => x.U16(value));
            }
            if (font.Element(M("vertAlign"))?.Attr("val") is { } va)
                Add(0x1B, x => x.U16(va == "superscript" ? 1 : va == "subscript" ? 2 : 0));
            if (font.Element(M("i")) is { } italic)
                Add(0x1C, x => x.U8(italic.BoolAttr("val", true) ? 1 : 0));
            if (font.Element(M("strike")) is { } strike)
                Add(0x1D, x => x.U8(strike.BoolAttr("val", true) ? 1 : 0));
            if (font.Element(M("outline")) is { } outline)
                Add(0x1E, x => x.U8(outline.BoolAttr("val", true) ? 1 : 0));
            if (font.Element(M("shadow")) is { } shadow)
                Add(0x1F, x => x.U8(shadow.BoolAttr("val", true) ? 1 : 0));
            if (font.Element(M("sz")) is { } sz)
                Add(0x24, x => x.U32((uint)Math.Round(sz.DoubleAttr("val") * 20)));
            if (font.Element(M("scheme"))?.Attr("val") is { } scheme)
                Add(0x25, x => x.U8(scheme == "major" ? 1 : scheme == "minor" ? 2 : 0));
        }

        if (dxf.Element(M("numFmt")) is { } numFmt)
        {
            Add(0x29, x => x.U16(numFmt.IntAttr("numFmtId")));
            if (numFmt.Attr("formatCode") is { } code)
                Add(0x26, x => x.ShortString(code));
        }

        if (dxf.Element(M("border")) is { } border)
        {
            for (var i = 0; i < DxfBorderSides.Length; i++)
            {
                if (border.Element(M(DxfBorderSides[i])) is not { } side)
                    continue;
                var style = Math.Max(0, Array.IndexOf(BorderStyleNames, side.Attr("style") ?? "none"));
                var type = 0x06 + i;
                Add(type, x =>
                {
                    WriteColor(x, side.Element(M("color")));
                    x.U16(style);
                });
            }
        }

        if (dxf.Element(M("alignment")) is { } alignment)
        {
            if (alignment.Attr("horizontal") is { } h)
                Add(0x0F, x => x.U8(Math.Max(0, Array.IndexOf(HorizontalNames, h))));
            if (alignment.Attr("vertical") is { } v)
                Add(0x10, x => x.U8(Math.Max(0, Array.IndexOf(VerticalNames, v))));
            if (alignment.Attribute("wrapText") is not null)
                Add(0x14, x => x.U8(alignment.BoolAttr("wrapText") ? 1 : 0));
        }

        if (dxf.Element(M("protection")) is { } protection)
        {
            if (protection.Attribute("locked") is not null)
                Add(0x2B, x => x.U8(protection.BoolAttr("locked") ? 1 : 0));
            if (protection.Attribute("hidden") is not null)
                Add(0x2C, x => x.U8(protection.BoolAttr("hidden") ? 1 : 0));
        }

        var b = new XlsbRecordBuilder();
        b.U16(0).U16(0).U16(props.Count);
        foreach (var (type, data) in props)
            b.U16(type).U16(data.Length + 4).Bytes(data);
        return b.ToArray();
    }
}
