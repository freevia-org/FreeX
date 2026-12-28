using System.Globalization;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// Per-<c>cellXfs</c> details ClosedXML does not expose, overlaid on the mapped cell style at load:
/// the named cell style an xf is based on (its <c>xfId</c>), and the effective colour of a fill
/// given as <c>rgb</c> plus <c>tint</c>, whose tint ClosedXML drops.
/// </summary>
internal sealed class XlsxCellXfMetadataTable
{
    public static readonly XlsxCellXfMetadataTable Empty = new([], []);

    private readonly string?[] _parentStyleNames;
    private readonly CellColor?[] _tintedFillColors;

    private XlsxCellXfMetadataTable(string?[] parentStyleNames, CellColor?[] tintedFillColors)
    {
        _parentStyleNames = parentStyleNames;
        _tintedFillColors = tintedFillColors;
        HasAny = parentStyleNames.Any(name => name is not null) || tintedFillColors.Any(color => color is not null);
    }

    public bool HasAny { get; }

    public bool Has(int xfIndex) =>
        xfIndex >= 0 && xfIndex < _parentStyleNames.Length &&
        (_parentStyleNames[xfIndex] is not null || _tintedFillColors[xfIndex] is not null);

    public void ApplyTo(CellStyle style, int xfIndex)
    {
        if (xfIndex < 0 || xfIndex >= _parentStyleNames.Length)
            return;

        if (_parentStyleNames[xfIndex] is { } name)
            style.ParentStyleName = name;
        if (_tintedFillColors[xfIndex] is { } tinted && style.FillThemeColor is null && style.GradientFill is null)
        {
            if (style.FillPatternStyle == CellFillPatternStyle.Solid)
                style.FillColor = tinted;
            else if (style.FillPatternStyle != CellFillPatternStyle.None && style.FillPatternThemeColor is null)
                style.FillPatternColor = tinted;
        }
    }

    public static XlsxCellXfMetadataTable Read(XDocument? stylesXml)
    {
        var root = stylesXml?.Root;
        if (root is null)
            return Empty;

        try
        {
            var ns = root.Name.Namespace;
            var cellXfs = root.Element(ns + "cellXfs")?.Elements(ns + "xf").ToList();
            if (cellXfs is not { Count: > 0 })
                return Empty;

            var styleNamesByXfId = new Dictionary<int, string>();
            foreach (var cellStyle in root.Element(ns + "cellStyles")?.Elements(ns + "cellStyle") ?? [])
            {
                var name = cellStyle.Attribute("name")?.Value?.Trim();
                if (string.IsNullOrEmpty(name) ||
                    (string?)cellStyle.Attribute("builtinId") == "0" ||
                    string.Equals(name, "Normal", StringComparison.OrdinalIgnoreCase) ||
                    !TryParseIndex(cellStyle.Attribute("xfId")?.Value, out var xfId))
                {
                    continue;
                }

                styleNamesByXfId.TryAdd(xfId, name);
            }

            var fills = root.Element(ns + "fills")?.Elements(ns + "fill").ToList() ?? [];
            var tintedFills = new CellColor?[fills.Count];
            for (var i = 0; i < fills.Count; i++)
            {
                // Only an rgb colour with a tint: theme and indexed colours already apply theirs.
                var foreground = fills[i].Element(ns + "patternFill")?.Element(ns + "fgColor");
                if (foreground?.Attribute("rgb") is not null &&
                    foreground.Attribute("tint") is not null &&
                    XlsxColorReader.ReadTint(foreground) is var tint && tint != 0 &&
                    XlsxColorReader.TryReadRgbColor(foreground, out var rgb))
                {
                    tintedFills[i] = WorkbookThemeTint.Apply(new CellColor(rgb.R, rgb.G, rgb.B), tint);
                }
            }

            var parentStyleNames = new string?[cellXfs.Count];
            var tintedFillColors = new CellColor?[cellXfs.Count];
            var any = false;
            for (var i = 0; i < cellXfs.Count; i++)
            {
                if (TryParseIndex(cellXfs[i].Attribute("xfId")?.Value, out var xfId) &&
                    styleNamesByXfId.TryGetValue(xfId, out var name))
                {
                    parentStyleNames[i] = name;
                    any = true;
                }

                if (TryParseIndex(cellXfs[i].Attribute("fillId")?.Value, out var fillId) &&
                    fillId < tintedFills.Length && tintedFills[fillId] is { } tinted)
                {
                    tintedFillColors[i] = tinted;
                    any = true;
                }
            }

            return any ? new XlsxCellXfMetadataTable(parentStyleNames, tintedFillColors) : Empty;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException)
        {
            return Empty;
        }
    }

    private static bool TryParseIndex(string? text, out int index) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out index) && index >= 0;
}
