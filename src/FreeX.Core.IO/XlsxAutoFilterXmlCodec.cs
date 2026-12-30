using System.Globalization;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

internal static class XlsxAutoFilterXmlCodec
{
    public static XElement WriteDynamicFilter(
        WorksheetAutoFilterDynamicFilterModel dynamicFilter,
        XNamespace spreadsheetNs)
    {
        var element = new XElement(spreadsheetNs + "dynamicFilter");
        element.SetAttributeValue("type", string.IsNullOrWhiteSpace(dynamicFilter.Type) ? "aboveAverage" : dynamicFilter.Type);
        if (dynamicFilter.ValueRaw is not null)
            element.SetAttributeValue("val", dynamicFilter.ValueRaw);
        else if (dynamicFilter.Value is not null)
            element.SetAttributeValue("val", dynamicFilter.Value.Value.ToString(CultureInfo.InvariantCulture));
        if (dynamicFilter.MaxValueRaw is not null)
            element.SetAttributeValue("maxVal", dynamicFilter.MaxValueRaw);
        else if (dynamicFilter.MaxValue is not null)
            element.SetAttributeValue("maxVal", dynamicFilter.MaxValue.Value.ToString(CultureInfo.InvariantCulture));
        XlsxWorksheetNativeMetadataHelpers.ApplyNativeAttributesIfMissing(element, dynamicFilter.NativeAttributes);
        return element;
    }

    public static WorksheetAutoFilterDynamicFilterModel? ReadDynamicFilter(XElement? dynamicFilter)
    {
        if (dynamicFilter is null)
            return null;

        var nativeAttributes = dynamicFilter.Attributes()
            .Where(attribute =>
                !IsModeledAttribute(attribute, "type") &&
                !IsModeledAttribute(attribute, "val") &&
                !IsModeledAttribute(attribute, "maxVal"))
            .ToDictionary(attribute => attribute.Name.ToString(), attribute => attribute.Value, StringComparer.Ordinal);
        return new WorksheetAutoFilterDynamicFilterModel(
            Type: dynamicFilter.Attribute("type")?.Value,
            Value: XlsxXmlAttributeReader.ReadDoubleAttribute(dynamicFilter, "val"),
            MaxValue: XlsxXmlAttributeReader.ReadDoubleAttribute(dynamicFilter, "maxVal"),
            ValueRaw: dynamicFilter.Attribute("val")?.Value,
            MaxValueRaw: dynamicFilter.Attribute("maxVal")?.Value,
            NativeAttributes: nativeAttributes.Count == 0 ? null : nativeAttributes);
    }

    public static XElement WriteColorFilter(
        WorksheetAutoFilterColorFilterModel colorFilter,
        XNamespace spreadsheetNs,
        int? allocatedDxfId = null)
    {
        var element = new XElement(spreadsheetNs + "colorFilter");
        if (colorFilter.DifferentialFormatIdRaw is not null)
            element.SetAttributeValue("dxfId", colorFilter.DifferentialFormatIdRaw);
        else if (colorFilter.DifferentialFormatId is not null)
            element.SetAttributeValue("dxfId", colorFilter.DifferentialFormatId.Value.ToString(CultureInfo.InvariantCulture));
        else if (allocatedDxfId is not null)
            element.SetAttributeValue("dxfId", allocatedDxfId.Value.ToString(CultureInfo.InvariantCulture));

        if (colorFilter.CellColorRaw is not null)
            element.SetAttributeValue("cellColor", colorFilter.CellColorRaw);
        else
            element.SetAttributeValue("cellColor", colorFilter.CellColor ? "1" : "0");

        XlsxWorksheetNativeMetadataHelpers.ApplyNativeAttributesIfMissing(element, colorFilter.NativeAttributes);
        return element;
    }

    public static WorksheetAutoFilterColorFilterModel? ReadColorFilter(
        XElement? colorFilter,
        IReadOnlyList<CellStyle>? differentialStyles = null)
    {
        if (colorFilter is null)
            return null;

        var nativeAttributes = colorFilter.Attributes()
            .Where(attribute =>
                !IsModeledAttribute(attribute, "dxfId") &&
                !IsModeledAttribute(attribute, "cellColor"))
            .ToDictionary(attribute => attribute.Name.ToString(), attribute => attribute.Value, StringComparer.Ordinal);
        var dxfId = XlsxXmlAttributeReader.ReadIntAttribute(colorFilter, "dxfId");
        var cellColor = XlsxXmlAttributeReader.ReadBoolAttribute(colorFilter, "cellColor", defaultValue: true);

        CellColor? resolvedColor = null;
        if (dxfId is { } dxfIndex && differentialStyles is not null && dxfIndex >= 0 && dxfIndex < differentialStyles.Count)
        {
            // Excel keeps a font-color filter's color in the dxf's fill, as for a cell-color filter;
            // a dxf with a font color (as FreeX wrote it before) is read too. CellStyle.FontColor
            // is black when the dxf has no font, so only the dxf's own font color counts.
            resolvedColor = ResolveColor(differentialStyles[dxfIndex], cellColor);
        }

        return new WorksheetAutoFilterColorFilterModel(
            DifferentialFormatId: dxfId,
            CellColor: cellColor,
            DifferentialFormatIdRaw: colorFilter.Attribute("dxfId")?.Value,
            CellColorRaw: colorFilter.Attribute("cellColor")?.Value,
            NativeAttributes: nativeAttributes.Count == 0 ? null : nativeAttributes,
            Color: resolvedColor);
    }

    /// <summary>
    /// The color a color filter's dxf names. Null for Excel's "No Fill" (a fill with pattern none) and
    /// "Automatic" font color (an automatic fill color), which match cells with no color of their own.
    /// </summary>
    internal static CellColor? ResolveColor(CellStyle dxfStyle, bool cellColor)
    {
        if (dxfStyle.FillPatternStyle is CellFillPatternStyle.None && dxfStyle.DxfFontColor is null)
            return null;
        return cellColor ? dxfStyle.FillColor : dxfStyle.DxfFontColor ?? dxfStyle.FillColor;
    }

    public static XElement WriteIconFilter(WorksheetAutoFilterIconFilterModel iconFilter, XNamespace spreadsheetNs)
    {
        var element = new XElement(spreadsheetNs + "iconFilter");
        if (!string.IsNullOrWhiteSpace(iconFilter.IconSet))
            element.SetAttributeValue("iconSet", IsNoIconFilter(iconFilter) ? "3Arrows" : iconFilter.IconSet);
        if (!IsNoIconFilter(iconFilter))
        {
            if (iconFilter.IconIdRaw is not null)
                element.SetAttributeValue("iconId", iconFilter.IconIdRaw);
            else if (iconFilter.IconId is not null)
                element.SetAttributeValue("iconId", iconFilter.IconId.Value.ToString(CultureInfo.InvariantCulture));
        }
        XlsxWorksheetNativeMetadataHelpers.ApplyNativeAttributesIfMissing(element, iconFilter.NativeAttributes);
        return element;
    }

    public static WorksheetAutoFilterIconFilterModel? ReadIconFilter(XElement? iconFilter)
    {
        if (iconFilter is null)
            return null;

        var nativeAttributes = iconFilter.Attributes()
            .Where(attribute => !IsModeledAttribute(attribute, "iconSet") && !IsModeledAttribute(attribute, "iconId"))
            .ToDictionary(attribute => attribute.Name.ToString(), attribute => attribute.Value, StringComparer.Ordinal);
        var iconIdRaw = iconFilter.Attribute("iconId")?.Value;
        return new WorksheetAutoFilterIconFilterModel(
            IconSet: iconIdRaw is null ? "NoIcons" : iconFilter.Attribute("iconSet")?.Value,
            IconId: XlsxXmlAttributeReader.ReadIntAttribute(iconFilter, "iconId"),
            IconIdRaw: iconIdRaw,
            NativeAttributes: nativeAttributes.Count == 0 ? null : nativeAttributes);
    }

    public static bool IsNoIconFilter(WorksheetAutoFilterIconFilterModel filter) =>
        (filter.IconId is null && filter.IconIdRaw is null) ||
        string.Equals(filter.IconSet, "NoIcons", StringComparison.OrdinalIgnoreCase);

    public static XElement WriteDateGroupItem(
        WorksheetAutoFilterDateGroupItemModel dateGroup,
        XNamespace spreadsheetNs)
    {
        var element = new XElement(spreadsheetNs + "dateGroupItem");
        SetRawOrIntAttribute(element, "year", dateGroup.YearRaw, dateGroup.Year);
        SetRawOrIntAttribute(element, "month", dateGroup.MonthRaw, dateGroup.Month);
        SetRawOrIntAttribute(element, "day", dateGroup.DayRaw, dateGroup.Day);
        SetRawOrIntAttribute(element, "hour", dateGroup.HourRaw, dateGroup.Hour);
        SetRawOrIntAttribute(element, "minute", dateGroup.MinuteRaw, dateGroup.Minute);
        SetRawOrIntAttribute(element, "second", dateGroup.SecondRaw, dateGroup.Second);
        if (!string.IsNullOrWhiteSpace(dateGroup.DateTimeGrouping))
            element.SetAttributeValue("dateTimeGrouping", dateGroup.DateTimeGrouping);

        XlsxWorksheetNativeMetadataHelpers.ApplyNativeAttributesIfMissing(element, dateGroup.NativeAttributes);
        return element;
    }

    public static WorksheetAutoFilterDateGroupItemModel ReadDateGroupItem(XElement dateGroup)
    {
        var nativeAttributes = dateGroup.Attributes()
            .Where(attribute =>
                !IsModeledAttribute(attribute, "year") &&
                !IsModeledAttribute(attribute, "month") &&
                !IsModeledAttribute(attribute, "day") &&
                !IsModeledAttribute(attribute, "hour") &&
                !IsModeledAttribute(attribute, "minute") &&
                !IsModeledAttribute(attribute, "second") &&
                !IsModeledAttribute(attribute, "dateTimeGrouping"))
            .ToDictionary(attribute => attribute.Name.ToString(), attribute => attribute.Value, StringComparer.Ordinal);

        return new WorksheetAutoFilterDateGroupItemModel(
            Year: XlsxXmlAttributeReader.ReadIntAttribute(dateGroup, "year"),
            Month: XlsxXmlAttributeReader.ReadIntAttribute(dateGroup, "month"),
            Day: XlsxXmlAttributeReader.ReadIntAttribute(dateGroup, "day"),
            Hour: XlsxXmlAttributeReader.ReadIntAttribute(dateGroup, "hour"),
            Minute: XlsxXmlAttributeReader.ReadIntAttribute(dateGroup, "minute"),
            Second: XlsxXmlAttributeReader.ReadIntAttribute(dateGroup, "second"),
            DateTimeGrouping: dateGroup.Attribute("dateTimeGrouping")?.Value,
            YearRaw: dateGroup.Attribute("year")?.Value,
            MonthRaw: dateGroup.Attribute("month")?.Value,
            DayRaw: dateGroup.Attribute("day")?.Value,
            HourRaw: dateGroup.Attribute("hour")?.Value,
            MinuteRaw: dateGroup.Attribute("minute")?.Value,
            SecondRaw: dateGroup.Attribute("second")?.Value,
            NativeAttributes: nativeAttributes.Count == 0 ? null : nativeAttributes);
    }

    private static void SetRawOrIntAttribute(XElement element, string name, string? rawValue, int? value)
    {
        if (rawValue is not null)
            element.SetAttributeValue(name, rawValue);
        else if (value is not null)
            element.SetAttributeValue(name, value.Value.ToString(CultureInfo.InvariantCulture));
    }

    private static bool IsModeledAttribute(XAttribute attribute, string localName) =>
        attribute.Name.NamespaceName.Length == 0 && attribute.Name.LocalName == localName;
}
