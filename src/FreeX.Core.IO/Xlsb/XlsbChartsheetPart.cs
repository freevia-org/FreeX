using System.Globalization;
using System.Xml.Linq;
using static FreeX.Core.IO.Xlsb.XlsbXml;

namespace FreeX.Core.IO.Xlsb;

/// <summary>
/// Converts a chart sheet part between SpreadsheetML (chartsheetN.xml) and BIFF12 (chartsheetN.bin).
/// A chart sheet holds no cells: its properties, views, protection, page layout and the relationship
/// to the drawing that carries the chart. The drawing and chart parts are shared by both formats.
/// </summary>
internal static class XlsbChartsheetPart
{
    public const string ContentType = "application/vnd.ms-excel.chartsheet";
    public const string XmlContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.chartsheet+xml";

    // CT_Chartsheet child order.
    private static readonly string[] ElementOrder =
    [
        "sheetPr", "sheetViews", "sheetProtection", "customSheetViews", "pageMargins", "pageSetup", "headerFooter",
        "drawing", "legacyDrawing", "legacyDrawingHF", "drawingHF", "picture", "webPublishItems", "extLst",
    ];

    public static byte[] Write(XDocument chartsheet, ISet<string> droppedRelationshipIds, XlsbWarnings warnings)
    {
        var root = chartsheet.Root ?? new XElement(M("chartsheet"));
        using var stream = new MemoryStream();
        var writer = new XlsbRecordWriter(stream);
        var b = new XlsbRecordBuilder();

        writer.Write(XlsbRecordType.BeginSheet);

        // BrtCsProp
        var sheetPr = root.Element(M("sheetPr"));
        b.Clear().U16(sheetPr?.BoolAttr("published", true) ?? true ? 0x0001 : 0);
        if (sheetPr?.Element(M("tabColor")) is { } tab)
            WriteColor(b, tab);
        else
            b.U8(0x00).U8(0x40).U16(0).U32(0xFF000000);
        b.WideString(sheetPr?.Attr("codeName") ?? string.Empty);
        writer.Write(XlsbRecordType.CsProp, b);

        // CSVIEWS: at least one view.
        var views = root.Element(M("sheetViews"))?.Elements(M("sheetView")).ToList() ?? [];
        writer.Write(XlsbRecordType.BeginCsViews);
        if (views.Count == 0)
            WriteView(writer, b, null);
        foreach (var view in views)
            WriteView(writer, b, view);
        writer.Write(XlsbRecordType.EndCsViews);

        foreach (var element in root.Elements())
        {
            switch (element.Name.LocalName)
            {
                case "sheetPr" or "sheetViews":
                    break;
                case "sheetProtection":
                {
                    if (XlsbPasswordHash.HasUnreadable(element, "") && element.Attribute("password") is null)
                        warnings.Add("[xlsb]: A sheet protection password could not be read from its hash; the sheet stays protected without a password.");
                    // BrtCsProtectionIso with the password's hash (SHA-512), as Excel writes it.
                    if (XlsbPasswordHash.From(element, "") is { } passwordHash)
                    {
                        writer.Write(XlsbRecordType.CsProtectionIso, XlsbPasswordHash.Write(b.Clear()
                            .U32(passwordHash.SpinCount)
                            .I32(element.BoolAttr("content") ? 1 : 0)
                            .I32(element.BoolAttr("objects") ? 1 : 0), passwordHash));
                    }

                    var password = element.Attr("password") is { } hex && ushort.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hash)
                        ? hash
                        : (ushort)0;
                    writer.Write(XlsbRecordType.CsProtection, b.Clear()
                        .U16(password)
                        .I32(element.BoolAttr("content") ? 1 : 0)
                        .I32(element.BoolAttr("objects") ? 1 : 0));
                    break;
                }
                case "pageMargins":
                    writer.Write(XlsbRecordType.Margins, b.Clear()
                        .F64(element.DoubleAttr("left", 0.7)).F64(element.DoubleAttr("right", 0.7))
                        .F64(element.DoubleAttr("top", 0.75)).F64(element.DoubleAttr("bottom", 0.75))
                        .F64(element.DoubleAttr("header", 0.3)).F64(element.DoubleAttr("footer", 0.3)));
                    break;
                case "pageSetup":
                    WritePageSetup(writer, b, element);
                    break;
                case "headerFooter":
                    XlsbWorksheetWriter.WriteHeaderFooter(writer, b, element);
                    break;
                case "drawing":
                    WriteRelationship(writer, b, element, XlsbRecordType.Drawing, droppedRelationshipIds);
                    break;
                case "legacyDrawing":
                    WriteRelationship(writer, b, element, XlsbRecordType.LegacyDrawing, droppedRelationshipIds);
                    break;
                case "legacyDrawingHF":
                    WriteRelationship(writer, b, element, XlsbRecordType.LegacyDrawingHf, droppedRelationshipIds);
                    break;
                case "picture":
                    WriteRelationship(writer, b, element, XlsbRecordType.BkHim, droppedRelationshipIds);
                    break;
                case "extLst":
                    break;
                default:
                    warnings.Add($"[xlsb]: The chart sheet element <{element.Name.LocalName}> is not written to .xlsb files yet, so it was left out.");
                    break;
            }
        }

        writer.Write(XlsbRecordType.EndSheet);
        return stream.ToArray();
    }

    private static void WriteView(XlsbRecordWriter writer, XlsbRecordBuilder b, XElement? view)
    {
        var flags = (view?.BoolAttr("tabSelected") == true ? 0x1 : 0) | (view?.BoolAttr("zoomToFit") == true ? 0x2 : 0);
        writer.Write(XlsbRecordType.BeginCsView, b.Clear()
            .U16(flags)
            .I32(view?.IntAttr("zoomScale", 100) ?? 100)
            .I32(view?.IntAttr("workbookViewId") ?? 0));
        writer.Write(XlsbRecordType.EndCsView);
    }

    // BrtCsPageSetup
    private static void WritePageSetup(XlsbRecordWriter writer, XlsbRecordBuilder b, XElement setup)
    {
        var flags = 0;
        var orientation = setup.Attr("orientation");
        if (orientation == "landscape") flags |= 0x0001;
        if (setup.BoolAttr("blackAndWhite")) flags |= 0x0004;
        if (orientation is null or "default") flags |= 0x0008;
        if (setup.BoolAttr("useFirstPageNumber")) flags |= 0x0010;
        if (setup.BoolAttr("draft")) flags |= 0x0020;
        writer.Write(XlsbRecordType.CsPageSetup, b.Clear()
            .I32(setup.IntAttr("paperSize", 1))
            .I32(setup.IntAttr("horizontalDpi", 600))
            .I32(setup.IntAttr("verticalDpi", 600))
            .I32(setup.IntAttr("copies", 1))
            .U16(setup.IntAttr("firstPageNumber", 1) & 0xFFFF)
            .U16(flags)
            .NullableWideString(setup.Attribute(Rel + "id")?.Value ?? string.Empty));
    }

    private static void WriteRelationship(XlsbRecordWriter writer, XlsbRecordBuilder b, XElement element, int type, ISet<string> dropped)
    {
        var id = element.Attribute(Rel + "id")?.Value;
        if (string.IsNullOrEmpty(id) || dropped.Contains(id))
            return;
        writer.Write(type, b.Clear().WideString(id));
    }

    public static XDocument Read(byte[] bytes, XlsbWarnings? warnings = null, string sheetName = "")
    {
        var elements = new List<XElement>();
        XElement? views = null;
        XElement? passwordHash = null;
        foreach (var record in XlsbRecordReader.ReadAll(bytes))
        {
            var r = new XlsbPayloadReader(record.Data);
            switch (record.Type)
            {
                case XlsbRecordType.CsProp:
                {
                    var flags = r.U16();
                    var sheetPr = new XElement(M("sheetPr"));
                    if ((flags & 0x1) == 0) sheetPr.SetAttributeValue("published", "0");
                    var tab = r.Remaining >= 8 ? ReadColor(r, "tabColor") : null;
                    var codeName = r.Remaining >= 4 ? r.WideString() : string.Empty;
                    if (codeName.Length > 0) sheetPr.SetAttributeValue("codeName", codeName);
                    if (tab is not null && tab.Attribute("auto") is null)
                        sheetPr.Add(tab);
                    if (sheetPr.HasAttributes || sheetPr.HasElements)
                        elements.Add(sheetPr);
                    break;
                }
                case XlsbRecordType.BeginCsViews:
                    views = new XElement(M("sheetViews"));
                    elements.Add(views);
                    break;
                case XlsbRecordType.BeginCsView:
                {
                    var flags = r.U16();
                    var zoom = r.I32();
                    var workbookView = r.I32();
                    var view = new XElement(M("sheetView"));
                    if ((flags & 0x1) != 0) view.SetAttributeValue("tabSelected", "1");
                    if (zoom != 100 && zoom > 0) view.SetAttributeValue("zoomScale", zoom);
                    view.SetAttributeValue("workbookViewId", workbookView);
                    if ((flags & 0x2) != 0) view.SetAttributeValue("zoomToFit", "1");
                    views?.Add(view);
                    break;
                }
                case XlsbRecordType.CsProtectionIso:
                {
                    // The password's hash; the BrtCsProtection after it repeats the flags.
                    passwordHash = XlsbPasswordHash.TryRead(M("sheetProtection"), hash =>
                    {
                        var spinCount = r.U32();
                        r.Skip(8);
                        XlsbPasswordHash.Read(r, spinCount, hash, "");
                    });
                    if (passwordHash is null)
                        warnings?.Add($"[xlsb]: The protection password of chart sheet \"{sheetName}\" could not be read; the sheet stays protected without a password.");
                    break;
                }
                case XlsbRecordType.CsProtection:
                {
                    var password = r.U16();
                    var content = r.I32();
                    var objects = r.I32();
                    var protection = new XElement(M("sheetProtection"), passwordHash?.Attributes());
                    passwordHash = null;
                    if (password != 0) protection.SetAttributeValue("password", password.ToString("X4", CultureInfo.InvariantCulture));
                    if (content != 0) protection.SetAttributeValue("content", "1");
                    if (objects != 0) protection.SetAttributeValue("objects", "1");
                    elements.Add(protection);
                    break;
                }
                case XlsbRecordType.Margins:
                    elements.Add(new XElement(M("pageMargins"),
                        new XAttribute("left", Num(r.F64())), new XAttribute("right", Num(r.F64())),
                        new XAttribute("top", Num(r.F64())), new XAttribute("bottom", Num(r.F64())),
                        new XAttribute("header", Num(r.F64())), new XAttribute("footer", Num(r.F64()))));
                    break;
                case XlsbRecordType.CsPageSetup:
                {
                    var paper = r.I32();
                    var hDpi = r.I32();
                    var vDpi = r.I32();
                    var copies = r.I32();
                    var firstPage = r.U16();
                    var flags = r.U16();
                    var relId = r.Remaining >= 4 ? r.NullableWideString() : null;
                    var setup = new XElement(M("pageSetup"));
                    if (paper != 1) setup.SetAttributeValue("paperSize", paper);
                    if (firstPage != 1) setup.SetAttributeValue("firstPageNumber", firstPage);
                    if ((flags & 0x0008) == 0) setup.SetAttributeValue("orientation", (flags & 0x0001) != 0 ? "landscape" : "portrait");
                    if ((flags & 0x0004) != 0) setup.SetAttributeValue("blackAndWhite", "1");
                    if ((flags & 0x0020) != 0) setup.SetAttributeValue("draft", "1");
                    if ((flags & 0x0010) != 0) setup.SetAttributeValue("useFirstPageNumber", "1");
                    if (hDpi != 600) setup.SetAttributeValue("horizontalDpi", hDpi);
                    if (vDpi != 600) setup.SetAttributeValue("verticalDpi", vDpi);
                    if (copies != 1) setup.SetAttributeValue("copies", copies);
                    if (!string.IsNullOrEmpty(relId)) setup.SetAttributeValue(Rel + "id", relId);
                    elements.Add(setup);
                    break;
                }
                case XlsbRecordType.BeginHeaderFooter:
                    if (XlsbWorksheetReader.ReadHeaderFooter(r) is { } headerFooter)
                        elements.Add(headerFooter);
                    break;
                case XlsbRecordType.Drawing:
                    elements.Add(new XElement(M("drawing"), new XAttribute(Rel + "id", r.WideString())));
                    break;
                case XlsbRecordType.LegacyDrawing:
                    elements.Add(new XElement(M("legacyDrawing"), new XAttribute(Rel + "id", r.WideString())));
                    break;
                case XlsbRecordType.LegacyDrawingHf:
                    elements.Add(new XElement(M("legacyDrawingHF"), new XAttribute(Rel + "id", r.WideString())));
                    break;
                case XlsbRecordType.BkHim:
                    elements.Add(new XElement(M("picture"), new XAttribute(Rel + "id", r.WideString())));
                    break;
            }
        }

        if (views is null || !views.HasElements)
        {
            if (views is not null)
                elements.Remove(views);
            elements.Add(new XElement(M("sheetViews"), new XElement(M("sheetView"), new XAttribute("workbookViewId", "0"))));
        }

        var root = new XElement(M("chartsheet"), new XAttribute(XNamespace.Xmlns + "r", Rel.NamespaceName));
        root.Add(elements.OrderBy(e => Array.IndexOf(ElementOrder, e.Name.LocalName)));
        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root);
    }
}
