using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

internal static class XlsxWorksheetPageMarginsMetadataWriter
{
    public static void Save(Stream xlsxStream, Workbook workbook, XlsxWorkbookWorksheetPathMap? worksheetPathMap)
    {
        if (worksheetPathMap is null)
            return;

        using var session = new XlsxWorksheetXmlEditSession(xlsxStream, worksheetPathMap);
        Save(session, workbook);
    }

    internal static void Save(XlsxWorksheetXmlEditSession session, Workbook workbook)
    {
        XNamespace worksheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

        foreach (var sheet in workbook.Sheets)
        {
            var metadata = sheet.PageMarginsMetadata;
            if (metadata is null)
                continue;

            if (!session.TryGetWorksheet(sheet, out var worksheetEdit))
                continue;

            var root = worksheetEdit.Root;
            var pageMargins = root.Element(worksheetNs + "pageMargins");
            if (pageMargins is null)
            {
                pageMargins = new XElement(worksheetNs + "pageMargins");
                XlsxWorksheetElementOrder.Insert(root, pageMargins);
            }

            var (pmAttrs, pmChildren) = XmlNativeBagSerializer.Deserialize(metadata.Get("pageMargins"));
            XlsxWorksheetNativeMetadataHelpers.ApplyNativeAttributes(
                pageMargins,
                pmAttrs,
                ["left", "right", "top", "bottom", "header", "footer"]);

            XlsxWorksheetNativeMetadataHelpers.ReplaceChildrenFromNativeXml(pageMargins, pmChildren);

            XlsxWorksheetPageLayoutNormalizer.NormalizePageMargins(pageMargins);
            session.MarkDirty(worksheetEdit);
        }
    }

}
