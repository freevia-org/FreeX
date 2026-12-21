using System.Globalization;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

internal static class XlsxChartMetadataReader
{
    private static readonly XNamespace ChartNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Chart14Ns = "http://schemas.microsoft.com/office/drawing/2007/8/2/chart";
    private static readonly XNamespace DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace OfficeRelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static void ApplyPackageMetadata(XDocument chartXml, ChartModel chart)
    {
        chart.Uses1904DateSystem = XlsxChartScalarReader.IsTrue(chartXml.Root?
            .Element(ChartNs + "date1904")?
            .Attribute("val")?
            .Value);

        chart.Language = chartXml.Root?
            .Element(ChartNs + "lang")?
            .Attribute("val")?
            .Value;

        var styleValue = chartXml.Root?
            .Element(ChartNs + "style")?
            .Attribute("val")?
            .Value;
        if (int.TryParse(styleValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var styleId))
            chart.ChartStyleId = styleId;

        chart.ColorMapOverride = ReadColorMapOverride(chartXml.Root?.Element(ChartNs + "clrMapOvr"));
        chart.ExternalData = ReadExternalData(chartXml.Root?.Element(ChartNs + "externalData"));
        chart.UserShapes = ReadUserShapes(chartXml.Root?.Element(ChartNs + "userShapes"));
        chart.Protection = ReadProtection(chartXml.Root?.Element(ChartNs + "protection"));
        chart.PrintSettings = ReadPrintSettings(chartXml.Root?.Element(ChartNs + "printSettings"));
        ApplyDefaultTextProperties(chartXml.Root?.Element(ChartNs + "txPr"), chart);
        ApplyPivotChartFieldButtonMetadata(chartXml.Root?.Element(ChartNs + "chart"), chart);

        chart.RoundedCorners = XlsxChartScalarReader.IsTrue(chartXml.Root?
            .Element(ChartNs + "roundedCorners")?
            .Attribute("val")?
            .Value);
    }

    public static ChartManualLayoutModel? ReadManualLayout(XElement? layout)
    {
        var chartNs = layout?.Name.Namespace ?? ChartNs;
        var manualLayout = layout?.Element(chartNs + "manualLayout");
        if (manualLayout is null)
            return null;

        var result = new ChartManualLayoutModel
        {
            LayoutTarget = manualLayout.Element(chartNs + "layoutTarget")?.Attribute("val")?.Value,
            XMode = manualLayout.Element(chartNs + "xMode")?.Attribute("val")?.Value,
            YMode = manualLayout.Element(chartNs + "yMode")?.Attribute("val")?.Value,
            WidthMode = manualLayout.Element(chartNs + "wMode")?.Attribute("val")?.Value,
            HeightMode = manualLayout.Element(chartNs + "hMode")?.Attribute("val")?.Value,
            X = XlsxChartScalarReader.ReadOptionalDouble(manualLayout.Element(chartNs + "x")?.Attribute("val")?.Value),
            Y = XlsxChartScalarReader.ReadOptionalDouble(manualLayout.Element(chartNs + "y")?.Attribute("val")?.Value),
            Width = XlsxChartScalarReader.ReadOptionalDouble(manualLayout.Element(chartNs + "w")?.Attribute("val")?.Value),
            Height = XlsxChartScalarReader.ReadOptionalDouble(manualLayout.Element(chartNs + "h")?.Attribute("val")?.Value)
        };

        return string.IsNullOrWhiteSpace(result.LayoutTarget) &&
            string.IsNullOrWhiteSpace(result.XMode) &&
            string.IsNullOrWhiteSpace(result.YMode) &&
            string.IsNullOrWhiteSpace(result.WidthMode) &&
            string.IsNullOrWhiteSpace(result.HeightMode) &&
            result.X is null &&
            result.Y is null &&
            result.Width is null &&
            result.Height is null
            ? null
            : result;
    }

    private static void ApplyPivotChartFieldButtonMetadata(XElement? chartElement, ChartModel chart)
    {
        var pivotOptions = FirstDescendant(chartElement?.Element(ChartNs + "extLst"), Chart14Ns + "pivotOptions");
        if (pivotOptions is null)
            return;

        if (XlsxChartScalarReader.ReadOptionalBool(pivotOptions.Element(Chart14Ns + "dropZonesVisible")?.Attribute("val")?.Value) is { } visible)
            chart.ShowPivotChartFieldButtons = visible;
        if (XlsxChartScalarReader.ReadOptionalBool(pivotOptions.Element(Chart14Ns + "dropZoneFilter")?.Attribute("val")?.Value) is { } reportFilter)
            chart.ShowPivotChartReportFilterButtons = reportFilter;
        if (XlsxChartScalarReader.ReadOptionalBool(pivotOptions.Element(Chart14Ns + "dropZoneCategories")?.Attribute("val")?.Value) is { } axis)
            chart.ShowPivotChartAxisFieldButtons = axis;
        if (XlsxChartScalarReader.ReadOptionalBool(pivotOptions.Element(Chart14Ns + "dropZoneData")?.Attribute("val")?.Value) is { } values)
            chart.ShowPivotChartValueFieldButtons = values;
    }

    private static ChartColorMapOverrideModel? ReadColorMapOverride(XElement? colorMapOverride)
    {
        if (colorMapOverride is null)
            return null;

        var masterMapping = colorMapOverride.Element(DrawingNs + "masterClrMapping");
        var overrideMapping = colorMapOverride.Element(DrawingNs + "overrideClrMapping");
        var directMappings = colorMapOverride.Attributes()
            .Where(attribute => !attribute.IsNamespaceDeclaration)
            .ToList();
        if (masterMapping is null && overrideMapping is null && directMappings.Count == 0)
            return null;

        var result = new ChartColorMapOverrideModel
        {
            UseMasterColorMapping = masterMapping is not null
        };
        foreach (var attribute in directMappings)
        {
            var name = attribute.Name.LocalName;
            if (!DefaultChartColorMappings.TryGetValue(name, out var defaultValue) ||
                !string.Equals(attribute.Value, defaultValue, StringComparison.Ordinal))
            {
                result.OverrideMappings[name] = attribute.Value;
            }
        }

        if (overrideMapping is not null)
        {
            foreach (var attribute in overrideMapping.Attributes())
                result.OverrideMappings[attribute.Name.LocalName] = attribute.Value;
        }

        return !result.UseMasterColorMapping && result.OverrideMappings.Count == 0 ? null : result;
    }

    private static readonly IReadOnlyDictionary<string, string> DefaultChartColorMappings =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["bg1"] = "lt1",
            ["tx1"] = "dk1",
            ["bg2"] = "lt2",
            ["tx2"] = "dk2",
            ["accent1"] = "accent1",
            ["accent2"] = "accent2",
            ["accent3"] = "accent3",
            ["accent4"] = "accent4",
            ["accent5"] = "accent5",
            ["accent6"] = "accent6",
            ["hlink"] = "hlink",
            ["folHlink"] = "folHlink"
        };

    private static ChartExternalDataModel? ReadExternalData(XElement? externalData)
    {
        if (externalData is null)
            return null;

        var relationshipId = externalData.Attribute(OfficeRelNs + "id")?.Value;
        var autoUpdate = XlsxChartScalarReader.ReadOptionalBool(externalData
            .Element(ChartNs + "autoUpdate")?
            .Attribute("val")?
            .Value);
        if (string.IsNullOrWhiteSpace(relationshipId) && autoUpdate is null)
            return null;

        return new ChartExternalDataModel
        {
            RelationshipId = relationshipId,
            AutoUpdate = autoUpdate
        };
    }

    private static ChartProtectionModel? ReadProtection(XElement? protection)
    {
        if (protection is null)
            return null;

        return new ChartProtectionModel
        {
            ChartObject = ReadProtectionFlag(protection, "chartObject"),
            Data = ReadProtectionFlag(protection, "data"),
            Formatting = ReadProtectionFlag(protection, "formatting"),
            Selection = ReadProtectionFlag(protection, "selection"),
            UserInterface = ReadProtectionFlag(protection, "userInterface")
        };
    }

    private static bool? ReadProtectionFlag(XElement protection, string name) =>
        XlsxChartScalarReader.ReadOptionalBool(
            protection.Element(ChartNs + name)?.Attribute("val")?.Value ??
            protection.Attribute(name)?.Value);

    private static ChartPrintSettingsModel? ReadPrintSettings(XElement? printSettings)
    {
        if (printSettings is null)
            return null;

        var pageMargins = printSettings.Element(ChartNs + "pageMargins");
        var pageSetup = printSettings.Element(ChartNs + "pageSetup");
        var headerFooter = printSettings.Element(ChartNs + "headerFooter");
        return new ChartPrintSettingsModel
        {
            PageMargins = pageMargins is null ? null : new ChartPageMarginsModel
            {
                Left = XlsxChartScalarReader.ReadOptionalDouble(pageMargins.Attribute("l")?.Value),
                Right = XlsxChartScalarReader.ReadOptionalDouble(pageMargins.Attribute("r")?.Value),
                Top = XlsxChartScalarReader.ReadOptionalDouble(pageMargins.Attribute("t")?.Value),
                Bottom = XlsxChartScalarReader.ReadOptionalDouble(pageMargins.Attribute("b")?.Value),
                Header = XlsxChartScalarReader.ReadOptionalDouble(pageMargins.Attribute("header")?.Value),
                Footer = XlsxChartScalarReader.ReadOptionalDouble(pageMargins.Attribute("footer")?.Value)
            },
            PageSetup = pageSetup is null ? null : new ChartPageSetupModel
            {
                PaperSize = pageSetup.Attribute("paperSize")?.Value,
                Orientation = pageSetup.Attribute("orientation")?.Value,
                Copies = XlsxChartScalarReader.ReadOptionalInt(pageSetup.Attribute("copies")?.Value),
                UsePrinterDefaults = XlsxChartScalarReader.ReadOptionalBool(pageSetup.Attribute("usePrinterDefaults")?.Value),
                FirstPageNumber = XlsxChartScalarReader.ReadOptionalInt(pageSetup.Attribute("firstPageNumber")?.Value),
                UseFirstPageNumber = XlsxChartScalarReader.ReadOptionalBool(pageSetup.Attribute("useFirstPageNumber")?.Value),
                HorizontalDpi = XlsxChartScalarReader.ReadOptionalInt(pageSetup.Attribute("horizontalDpi")?.Value),
                VerticalDpi = XlsxChartScalarReader.ReadOptionalInt(pageSetup.Attribute("verticalDpi")?.Value),
                BlackAndWhite = XlsxChartScalarReader.ReadOptionalBool(pageSetup.Attribute("blackAndWhite")?.Value),
                Draft = XlsxChartScalarReader.ReadOptionalBool(pageSetup.Attribute("draft")?.Value)
            },
            HeaderFooter = headerFooter is null ? null : new ChartHeaderFooterModel
            {
                DifferentOddEven = XlsxChartScalarReader.ReadOptionalBool(headerFooter.Attribute("differentOddEven")?.Value),
                DifferentFirst = XlsxChartScalarReader.ReadOptionalBool(headerFooter.Attribute("differentFirst")?.Value),
                AlignWithMargins = XlsxChartScalarReader.ReadOptionalBool(headerFooter.Attribute("alignWithMargins")?.Value),
                OddHeader = ReadOptionalTextElement(headerFooter, "oddHeader"),
                OddFooter = ReadOptionalTextElement(headerFooter, "oddFooter"),
                EvenHeader = ReadOptionalTextElement(headerFooter, "evenHeader"),
                EvenFooter = ReadOptionalTextElement(headerFooter, "evenFooter"),
                FirstHeader = ReadOptionalTextElement(headerFooter, "firstHeader"),
                FirstFooter = ReadOptionalTextElement(headerFooter, "firstFooter")
            }
        };
    }

    private static ChartUserShapesModel? ReadUserShapes(XElement? userShapes)
    {
        if (userShapes is null)
            return null;

        var relationshipId = userShapes.Attribute(OfficeRelNs + "id")?.Value;
        return string.IsNullOrWhiteSpace(relationshipId)
            ? null
            : new ChartUserShapesModel { RelationshipId = relationshipId };
    }

    private static string? ReadOptionalTextElement(XElement parent, string localName)
    {
        var value = parent.Element(ChartNs + localName)?.Value;
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    // Axis label sizes inherit chartSpace text properties unless an axis supplies its own size.
    // Seed before axis metadata is read so even an explicit 11-point override is retained.
    public static void ApplyDefaultAxisLabelFontSizes(XDocument chartXml, ChartModel chart)
    {
        var properties = FirstDescendant(chartXml.Root?.Element(ChartNs + "txPr"), DrawingNs + "defRPr");
        if (!int.TryParse(properties?.Attribute("sz")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var size))
            return;

        var fontSize = Math.Clamp(size / 100.0, 6, 72);
        chart.XAxisLabelFontSize = fontSize;
        chart.YAxisLabelFontSize = fontSize;
    }

    private static void ApplyDefaultTextProperties(XElement? textPropertiesRoot, ChartModel chart)
    {
        var runProperties = FirstDescendant(textPropertiesRoot, DrawingNs + "defRPr");
        if (runProperties is null)
            return;

        if (int.TryParse(runProperties.Attribute("sz")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var size))
            chart.ChartDefaultFontSize = Math.Clamp(size / 100.0, 6, 72);

        var solidFill = runProperties.Element(DrawingNs + "solidFill");
        if (solidFill is not null && XlsxDrawingColorReader.TryReadThemeColorReference(solidFill, DrawingNs, out var themeColor))
        {
            chart.ChartDefaultTextThemeColor = themeColor;
            chart.ChartDefaultTextColor = null;
        }
        else if (solidFill is not null && XlsxDrawingColorReader.TryReadConcreteColor(solidFill, DrawingNs, out var color))
        {
            chart.ChartDefaultTextColor = color;
            chart.ChartDefaultTextThemeColor = null;
        }
    }

    private static XElement? FirstDescendant(XElement? element, XName name)
    {
        if (element is null)
            return null;

        foreach (var descendant in element.Descendants(name))
            return descendant;

        return null;
    }
}
