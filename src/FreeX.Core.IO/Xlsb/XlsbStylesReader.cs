using System.Globalization;
using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>Decodes the BIFF12 styles part (styles.bin) into a SpreadsheetML stylesheet (styles.xml).</summary>
internal sealed class XlsbStylesReader
{
    private readonly List<XElement> _fonts = [];

    /// <summary>The font table, for rich-text runs that refer to fonts by index.</summary>
    public IReadOnlyList<XElement> Fonts => _fonts;

    /// <summary>Run properties (&lt;rPr&gt;) for a font index, as rich-text runs store them.</summary>
    public XElement RunProperties(int fontIndex)
    {
        var rPr = new XElement(M("rPr"));
        if (fontIndex < 0 || fontIndex >= _fonts.Count)
            return rPr;
        foreach (var child in _fonts[fontIndex].Elements())
        {
            var copy = new XElement(child);
            if (copy.Name == M("name"))
                copy.Name = M("rFont");
            rPr.Add(copy);
        }
        // CT_RPrElt is a sequence: rFont first.
        var ordered = rPr.Elements().OrderBy(e => Array.IndexOf(RunOrder, e.Name.LocalName) is var i && i < 0 ? 99 : i).ToList();
        rPr.RemoveNodes();
        rPr.Add(ordered);
        return rPr;
    }

    private static readonly string[] RunOrder =
        ["rFont", "charset", "family", "b", "i", "strike", "outline", "shadow", "condense", "extend", "color", "sz", "u", "vertAlign", "scheme"];

    public XDocument Read(byte[] bytes)
    {
        var numFmts = new XElement(M("numFmts"));
        var fills = new XElement(M("fills"));
        var borders = new XElement(M("borders"));
        var styleXfs = new XElement(M("cellStyleXfs"));
        var cellXfs = new XElement(M("cellXfs"));
        var cellStyles = new XElement(M("cellStyles"));
        var dxfs = new XElement(M("dxfs"));
        XElement? tableStyles = null;
        XElement? tableStyle = null;
        XElement? indexedColors = null;
        var inCellXfs = false;

        foreach (var record in XlsbRecordReader.ReadAll(bytes))
        {
            var r = new XlsbPayloadReader(record.Data);
            switch (record.Type)
            {
                case XlsbRecordType.Fmt:
                {
                    var id = r.U16();
                    numFmts.Add(new XElement(M("numFmt"), new XAttribute("numFmtId", id), new XAttribute("formatCode", r.WideString())));
                    break;
                }
                case XlsbRecordType.Font:
                    _fonts.Add(ReadFont(r));
                    break;
                case XlsbRecordType.Fill:
                    fills.Add(ReadFill(r));
                    break;
                case XlsbRecordType.Border:
                    borders.Add(ReadBorder(r));
                    break;
                case XlsbRecordType.BeginCellXfs:
                    inCellXfs = true;
                    break;
                case XlsbRecordType.EndCellXfs:
                    inCellXfs = false;
                    break;
                case XlsbRecordType.Xf:
                    if (inCellXfs)
                        cellXfs.Add(ReadXf(r, isCellXf: true));
                    else
                        styleXfs.Add(ReadXf(r, isCellXf: false));
                    break;
                case XlsbRecordType.Style:
                {
                    var xfId = r.I32();
                    var flags = r.U16();
                    var builtinId = r.U8();
                    var level = r.U8();
                    var name = r.WideString();
                    var style = new XElement(M("cellStyle"), new XAttribute("name", name), new XAttribute("xfId", xfId));
                    if ((flags & 0x1) != 0)
                    {
                        style.SetAttributeValue("builtinId", builtinId);
                        if (builtinId is 1 or 2)
                            style.SetAttributeValue("iLevel", level);
                    }
                    if ((flags & 0x2) != 0) style.SetAttributeValue("hidden", "1");
                    if ((flags & 0x4) != 0) style.SetAttributeValue("customBuiltin", "1");
                    cellStyles.Add(style);
                    break;
                }
                case XlsbRecordType.Dxf:
                    dxfs.Add(ReadDxf(r));
                    break;
                case XlsbRecordType.BeginTableStyles:
                    r.I32();
                    tableStyles = new XElement(M("tableStyles"), new XAttribute("count", 0),
                        new XAttribute("defaultTableStyle", r.WideString()),
                        new XAttribute("defaultPivotStyle", r.WideString()));
                    break;
                case XlsbRecordType.BeginTableStyle when tableStyles is not null:
                {
                    var flags = r.U16();
                    r.U32();
                    tableStyle = new XElement(M("tableStyle"), new XAttribute("name", r.WideString()));
                    if ((flags & XlsbTableStyles.IsPivotFlag) == 0)
                        tableStyle.SetAttributeValue("pivot", "0");
                    if ((flags & XlsbTableStyles.IsTableFlag) == 0)
                        tableStyle.SetAttributeValue("table", "0");
                    tableStyles.Add(tableStyle);
                    tableStyles.SetAttributeValue("count", tableStyles.Elements(M("tableStyle")).Count());
                    break;
                }
                case XlsbRecordType.TableStyleElement when tableStyle is not null:
                {
                    var type = r.I32();
                    var size = r.I32();
                    var dxfId = r.I32();
                    if (XlsbTableStyles.ElementName(type) is not { } name)
                        break;
                    var element = new XElement(M("tableStyleElement"), new XAttribute("type", name));
                    if (XlsbTableStyles.HasStripeSize(type) && size > 1)
                        element.SetAttributeValue("size", size);
                    if (dxfId >= 0)
                        element.SetAttributeValue("dxfId", dxfId);
                    tableStyle.Add(element);
                    tableStyle.SetAttributeValue("count", tableStyle.Elements().Count());
                    break;
                }
                case XlsbRecordType.EndTableStyle:
                    tableStyle = null;
                    break;
                case XlsbRecordType.IndexedColor:
                {
                    indexedColors ??= new XElement(M("indexedColors"));
                    var red = r.U8();
                    var green = r.U8();
                    var blue = r.U8();
                    indexedColors.Add(new XElement(M("rgbColor"), new XAttribute("rgb", $"FF{red:X2}{green:X2}{blue:X2}")));
                    break;
                }
            }
        }

        if (_fonts.Count == 0)
            _fonts.Add(new XElement(M("font"), Val("sz", "11"), Val("name", "Calibri")));
        if (!fills.HasElements)
        {
            fills.Add(new XElement(M("fill"), new XElement(M("patternFill"), new XAttribute("patternType", "none"))));
            fills.Add(new XElement(M("fill"), new XElement(M("patternFill"), new XAttribute("patternType", "gray125"))));
        }
        if (!borders.HasElements)
            borders.Add(new XElement(M("border"), new XElement(M("left")), new XElement(M("right")), new XElement(M("top")), new XElement(M("bottom")), new XElement(M("diagonal"))));
        if (!styleXfs.HasElements)
            styleXfs.Add(new XElement(M("xf"), new XAttribute("numFmtId", 0), new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 0)));
        if (!cellXfs.HasElements)
            cellXfs.Add(new XElement(M("xf"), new XAttribute("numFmtId", 0), new XAttribute("fontId", 0), new XAttribute("fillId", 0), new XAttribute("borderId", 0), new XAttribute("xfId", 0)));
        if (!cellStyles.HasElements)
            cellStyles.Add(new XElement(M("cellStyle"), new XAttribute("name", "Normal"), new XAttribute("xfId", 0), new XAttribute("builtinId", 0)));

        var root = new XElement(M("styleSheet"));
        if (numFmts.HasElements)
            root.Add(Counted(numFmts));
        root.Add(Counted(new XElement(M("fonts"), _fonts.Select(f => new XElement(f)))));
        root.Add(Counted(fills), Counted(borders), Counted(styleXfs), Counted(cellXfs), Counted(cellStyles), Counted(dxfs));
        if (tableStyles is not null)
            root.Add(tableStyles);
        if (indexedColors is not null)
            root.Add(new XElement(M("colors"), indexedColors));
        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root);
    }

    private static XElement Counted(XElement element)
    {
        element.SetAttributeValue("count", element.Elements().Count());
        return element;
    }

    private static XElement Val(string name, object value) => new(M(name), new XAttribute("val", value));

    private static XElement ReadFont(XlsbPayloadReader r)
    {
        var height = r.U16();
        var flags = r.U16();
        var weight = r.U16();
        var escapement = r.U16();
        var underline = r.U8();
        var family = r.U8();
        var charset = r.U8();
        r.U8();
        var color = ReadColor(r, "color");
        var scheme = r.U8();
        var name = r.WideString();

        // CT_Font is a choice, but Excel writes this order.
        var font = new XElement(M("font"));
        if (weight >= 600) font.Add(new XElement(M("b")));
        if ((flags & 0x02) != 0) font.Add(new XElement(M("i")));
        if ((flags & 0x08) != 0) font.Add(new XElement(M("strike")));
        if ((flags & 0x10) != 0) font.Add(new XElement(M("outline")));
        if ((flags & 0x20) != 0) font.Add(new XElement(M("shadow")));
        if ((flags & 0x40) != 0) font.Add(new XElement(M("condense")));
        if ((flags & 0x80) != 0) font.Add(new XElement(M("extend")));
        var u = UnderlineName(underline);
        if (u is not null) font.Add(u == "single" ? new XElement(M("u")) : Val("u", u));
        if (escapement is 1 or 2) font.Add(Val("vertAlign", escapement == 1 ? "superscript" : "subscript"));
        font.Add(Val("sz", Num(height / 20.0)));
        if (color is not null && color.Attribute("auto") is null) font.Add(color);
        font.Add(Val("name", name));
        if (family != 0) font.Add(Val("family", family));
        if (charset != 0) font.Add(Val("charset", charset));
        if (scheme is 1 or 2) font.Add(Val("scheme", scheme == 1 ? "major" : "minor"));
        return font;
    }

    private static string? UnderlineName(int value) => value switch
    {
        0x01 => "single",
        0x02 => "double",
        0x21 => "singleAccounting",
        0x22 => "doubleAccounting",
        _ => null,
    };

    private static XElement ReadFill(XlsbPayloadReader r)
    {
        var pattern = r.I32();
        var fg = ReadColor(r, "fgColor");
        var bg = ReadColor(r, "bgColor");
        var gradientType = r.I32();
        var degree = r.F64();
        var left = r.F64();
        var right = r.F64();
        var top = r.F64();
        var bottom = r.F64();
        var stopCount = r.I32();
        if (pattern == 40)
        {
            var gradient = new XElement(M("gradientFill"));
            if (gradientType == 1)
            {
                gradient.SetAttributeValue("type", "path");
                if (left != 0) gradient.SetAttributeValue("left", Num(left));
                if (right != 0) gradient.SetAttributeValue("right", Num(right));
                if (top != 0) gradient.SetAttributeValue("top", Num(top));
                if (bottom != 0) gradient.SetAttributeValue("bottom", Num(bottom));
            }
            else if (degree != 0)
            {
                gradient.SetAttributeValue("degree", Num(degree));
            }
            for (var i = 0; i < stopCount && r.Remaining >= 16; i++)
            {
                var color = ReadColor(r, "color") ?? new XElement(M("color"), new XAttribute("auto", "1"));
                var position = r.F64();
                gradient.Add(new XElement(M("stop"), new XAttribute("position", Num(position)), color));
            }
            return new XElement(M("fill"), gradient);
        }

        var name = pattern >= 0 && pattern < XlsbStylesWriter.PatternNames.Length ? XlsbStylesWriter.PatternNames[pattern] : "none";
        var patternFill = new XElement(M("patternFill"), new XAttribute("patternType", name));
        if (pattern != 0)
        {
            if (fg is not null && !IsAutoIndex(fg, 64)) patternFill.Add(fg);
            if (bg is not null && !IsAutoIndex(bg, 65)) patternFill.Add(bg);
            if (fg is not null && IsAutoIndex(fg, 64) && name == "solid") patternFill.AddFirst(new XElement(M("fgColor"), new XAttribute("indexed", 64)));
            if (bg is not null && IsAutoIndex(bg, 65) && name == "solid") patternFill.Add(new XElement(M("bgColor"), new XAttribute("indexed", 64)));
        }
        return new XElement(M("fill"), patternFill);
    }

    private static bool IsAutoIndex(XElement color, int index) => color.Attribute("auto") is not null;

    private static readonly string[] BorderSides = ["top", "bottom", "left", "right", "diagonal"];

    private static XElement ReadBorder(XlsbPayloadReader r)
    {
        var flags = r.U8();
        var sides = new Dictionary<string, XElement>();
        foreach (var side in BorderSides)
        {
            var style = r.U16() & 0xFF;
            var color = ReadColor(r, "color");
            var element = new XElement(M(side));
            if (style > 0 && style < XlsbStylesWriter.BorderStyleNames.Length)
            {
                element.SetAttributeValue("style", XlsbStylesWriter.BorderStyleNames[style]);
                element.Add(color ?? new XElement(M("color"), new XAttribute("indexed", 64)));
            }
            sides[side] = element;
        }
        var border = new XElement(M("border"));
        if ((flags & 0x02) != 0) border.SetAttributeValue("diagonalUp", "1");
        if ((flags & 0x01) != 0) border.SetAttributeValue("diagonalDown", "1");
        border.Add(sides["left"], sides["right"], sides["top"], sides["bottom"], sides["diagonal"]);
        return border;
    }

    private static XElement ReadXf(XlsbPayloadReader r, bool isCellXf)
    {
        var parent = r.U16();
        var numFmt = r.U16();
        var font = r.U16();
        var fill = r.U16();
        var border = r.U16();
        var flags = r.U32();
        var grbit = r.Remaining >= 2 ? r.U16() : 0;

        var xf = new XElement(M("xf"),
            new XAttribute("numFmtId", numFmt),
            new XAttribute("fontId", font),
            new XAttribute("fillId", fill),
            new XAttribute("borderId", border));
        if (isCellXf)
            xf.SetAttributeValue("xfId", parent == 0xFFFF ? 0 : parent);
        if ((flags & 0x80000000) != 0)
            xf.SetAttributeValue("quotePrefix", "1");

        var used = isCellXf ? grbit & 0x3F : ~grbit & 0x3F;
        string[] applies = ["applyNumberFormat", "applyFont", "applyAlignment", "applyBorder", "applyFill", "applyProtection"];
        for (var i = 0; i < applies.Length; i++)
        {
            var on = (used & (1 << i)) != 0;
            if (isCellXf ? on : !on)
                xf.SetAttributeValue(applies[i], isCellXf ? "1" : "0");
        }

        var rotation = (int)(flags & 0xFF);
        var indent = (int)((flags >> 8) & 0xFF);
        var horizontal = (int)((flags >> 16) & 0x7);
        var vertical = (int)((flags >> 19) & 0x7);
        var alignment = new XElement(M("alignment"));
        if (horizontal != 0 && horizontal < XlsbStylesWriter.HorizontalNames.Length)
            alignment.SetAttributeValue("horizontal", XlsbStylesWriter.HorizontalNames[horizontal]);
        if (vertical != 2 && vertical < XlsbStylesWriter.VerticalNames.Length)
            alignment.SetAttributeValue("vertical", XlsbStylesWriter.VerticalNames[vertical]);
        if (rotation != 0) alignment.SetAttributeValue("textRotation", rotation);
        if ((flags & 0x00400000) != 0) alignment.SetAttributeValue("wrapText", "1");
        if (indent != 0) alignment.SetAttributeValue("indent", indent);
        if ((flags & 0x00800000) != 0) alignment.SetAttributeValue("justifyLastLine", "1");
        if ((flags & 0x01000000) != 0) alignment.SetAttributeValue("shrinkToFit", "1");
        var readingOrder = (int)((flags >> 26) & 0x3);
        if (readingOrder != 0) alignment.SetAttributeValue("readingOrder", readingOrder);
        if (alignment.HasAttributes)
            xf.Add(alignment);

        var locked = (flags & 0x10000000) != 0;
        var hidden = (flags & 0x20000000) != 0;
        if (!locked || hidden)
        {
            var protection = new XElement(M("protection"));
            if (!locked) protection.SetAttributeValue("locked", "0");
            if (hidden) protection.SetAttributeValue("hidden", "1");
            xf.Add(protection);
        }
        return xf;
    }

    private static readonly string[] DxfBorderSides = ["top", "bottom", "left", "right", "diagonal", "vertical", "horizontal"];

    private static XElement ReadDxf(XlsbPayloadReader r)
    {
        r.U16();
        r.U16();
        var count = r.U16();
        XElement? font = null, numFmt = null, fill = null, alignment = null, border = null, protection = null;
        string? formatCode = null;
        int? formatId = null;
        XElement Font() => font ??= new XElement(M("font"));
        XElement Pattern() => (fill ??= new XElement(M("fill"), new XElement(M("patternFill")))).Element(M("patternFill"))!;
        XElement Alignment() => alignment ??= new XElement(M("alignment"));
        XElement Protection() => protection ??= new XElement(M("protection"));
        var borderSides = new Dictionary<string, XElement>();
        var fontParts = new Dictionary<string, XElement>();

        for (var i = 0; i < count && r.Remaining >= 4; i++)
        {
            var type = r.U16();
            var size = r.U16();
            var dataLength = Math.Max(0, size - 4);
            if (dataLength > r.Remaining)
                break;
            var p = new XlsbPayloadReader(r.Bytes(dataLength).ToArray());
            switch (type)
            {
                case 0x00:
                {
                    var index = p.U8();
                    if (index < XlsbStylesWriter.PatternNames.Length)
                        Pattern().SetAttributeValue("patternType", XlsbStylesWriter.PatternNames[index]);
                    break;
                }
                case 0x01:
                    if (ReadColor(p, "fgColor") is { } fg) Pattern().Add(fg);
                    break;
                case 0x02:
                    if (ReadColor(p, "bgColor") is { } bg) Pattern().Add(bg);
                    break;
                case 0x05:
                    if (ReadColor(p, "color") is { } fontColor) fontParts["color"] = fontColor;
                    break;
                case >= 0x06 and <= 0x0C:
                {
                    var color = ReadColor(p, "color");
                    var style = p.U16() & 0xFF;
                    var side = new XElement(M(DxfBorderSides[type - 0x06]));
                    if (style > 0 && style < XlsbStylesWriter.BorderStyleNames.Length)
                    {
                        side.SetAttributeValue("style", XlsbStylesWriter.BorderStyleNames[style]);
                        if (color is not null) side.Add(color);
                    }
                    borderSides[DxfBorderSides[type - 0x06]] = side;
                    break;
                }
                case 0x0F:
                {
                    var h = p.U8();
                    if (h < XlsbStylesWriter.HorizontalNames.Length) Alignment().SetAttributeValue("horizontal", XlsbStylesWriter.HorizontalNames[h]);
                    break;
                }
                case 0x10:
                {
                    var v = p.U8();
                    if (v < XlsbStylesWriter.VerticalNames.Length) Alignment().SetAttributeValue("vertical", XlsbStylesWriter.VerticalNames[v]);
                    break;
                }
                case 0x11:
                    Alignment().SetAttributeValue("textRotation", p.U8());
                    break;
                case 0x12:
                    Alignment().SetAttributeValue("indent", p.U16());
                    break;
                case 0x14:
                    Alignment().SetAttributeValue("wrapText", p.U8() != 0 ? "1" : "0");
                    break;
                case 0x16:
                    Alignment().SetAttributeValue("shrinkToFit", p.U8() != 0 ? "1" : "0");
                    break;
                case 0x18:
                    fontParts["name"] = Val("name", p.ShortString());
                    break;
                case 0x19:
                    fontParts["b"] = Val("b", p.U16() >= 600 ? "1" : "0");
                    break;
                case 0x1A:
                {
                    var u = UnderlineName(p.U16());
                    fontParts["u"] = Val("u", u ?? "none");
                    break;
                }
                case 0x1B:
                {
                    var e = p.U16();
                    fontParts["vertAlign"] = Val("vertAlign", e == 1 ? "superscript" : e == 2 ? "subscript" : "baseline");
                    break;
                }
                case 0x1C: fontParts["i"] = Val("i", p.U8() != 0 ? "1" : "0"); break;
                case 0x1D: fontParts["strike"] = Val("strike", p.U8() != 0 ? "1" : "0"); break;
                case 0x1E: fontParts["outline"] = Val("outline", p.U8() != 0 ? "1" : "0"); break;
                case 0x1F: fontParts["shadow"] = Val("shadow", p.U8() != 0 ? "1" : "0"); break;
                case 0x20: fontParts["condense"] = Val("condense", p.U8() != 0 ? "1" : "0"); break;
                case 0x21: fontParts["extend"] = Val("extend", p.U8() != 0 ? "1" : "0"); break;
                case 0x24: fontParts["sz"] = Val("sz", Num(p.U32() / 20.0)); break;
                case 0x25:
                {
                    var s = p.U8();
                    fontParts["scheme"] = Val("scheme", s == 1 ? "major" : s == 2 ? "minor" : "none");
                    break;
                }
                case 0x26: formatCode = p.ShortString(); break;
                case 0x29: formatId = p.U16(); break;
                case 0x2B: Protection().SetAttributeValue("locked", p.U8() != 0 ? "1" : "0"); break;
                case 0x2C: Protection().SetAttributeValue("hidden", p.U8() != 0 ? "1" : "0"); break;
            }
        }

        if (fontParts.Count > 0)
        {
            string[] order = ["b", "i", "strike", "condense", "extend", "outline", "shadow", "u", "vertAlign", "sz", "color", "name", "scheme"];
            foreach (var key in order)
            {
                if (fontParts.TryGetValue(key, out var part))
                    Font().Add(part);
            }
        }
        if (formatId is not null || formatCode is not null)
        {
            numFmt = new XElement(M("numFmt"), new XAttribute("numFmtId", formatId ?? 164), new XAttribute("formatCode", formatCode ?? string.Empty));
        }
        if (borderSides.Count > 0)
        {
            border = new XElement(M("border"));
            foreach (var key in new[] { "left", "right", "top", "bottom", "diagonal", "vertical", "horizontal" })
            {
                if (borderSides.TryGetValue(key, out var side))
                    border.Add(side);
            }
        }
        if (fill is not null)
        {
            var pattern = fill.Element(M("patternFill"))!;
            var ordered = pattern.Elements().OrderBy(e => e.Name.LocalName == "fgColor" ? 0 : 1).ToList();
            pattern.RemoveNodes();
            pattern.Add(ordered);
        }

        var dxf = new XElement(M("dxf"));
        foreach (var part in new[] { font, numFmt, fill, alignment, protection, border })
        {
            if (part is not null)
                dxf.Add(part);
        }
        return dxf;
    }
}
