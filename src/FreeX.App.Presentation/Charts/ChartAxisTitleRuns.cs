using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using FreeX.Core.Model;
using Free.Shared.Drawing;

namespace FreeX.App.Presentation.Charts;

/// <summary>Reads the rich text retained for an axis title when it still matches the displayed title.</summary>
public static class ChartAxisTitleRuns
{
    private static readonly XNamespace Chart = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";

    public sealed record TitleRun(string Text, bool? Bold = null, bool? Italic = null,
        bool? Underline = null, double? FontSize = null, string? FontFamily = null, CellColor? Color = null,
        bool Strike = false, int Baseline = 0, double Opacity = 1);

    /// <summary>Reads authored label runs when they contain formatting beyond plain text.</summary>
    public static IReadOnlyList<TitleRun>? ReadStyledDataLabel(string? xml, string text, WorkbookTheme theme)
    {
        var runs = Read(xml, text, theme);
        return runs is not null && runs.Any(run => run.Bold.HasValue || run.Italic.HasValue ||
            run.Underline.HasValue || run.FontSize.HasValue || run.FontFamily is not null ||
            run.Color.HasValue || run.Strike || run.Baseline != 0 || run.Opacity != 1)
            ? runs : null;
    }

    public static IReadOnlyList<TitleRun>? Read(string? xml, string title, WorkbookTheme theme)
    {
        if (string.IsNullOrWhiteSpace(xml))
            return null;

        try
        {
            var root = XElement.Parse(xml, LoadOptions.PreserveWhitespace);
            var tx = root.Name == Chart + "tx" ? root : root.Element(Chart + "tx");
            // A linked title's displayed text can change independently of its cached string.
            // Its text properties still apply to the current value.
            var textProperties = root.Element(Chart + "txPr")?.Element(Drawing + "p");
            var titleDefaults = textProperties?.Element(Drawing + "pPr")?.Element(Drawing + "defRPr")
                ?? textProperties?.Element(Drawing + "endParaRPr");
            if (tx?.Element(Chart + "strRef") is not null)
                return titleDefaults is null || string.IsNullOrEmpty(title)
                    ? null : [ReadRun(title, null, titleDefaults, null, theme)];
            if (tx?.Element(Chart + "rich") is not { } rich)
                return null;

            var result = new List<TitleRun>();
            var paragraphs = rich.Elements(Drawing + "p").ToArray();
            for (var index = 0; index < paragraphs.Length; index++)
            {
                if (index > 0)
                    result.Add(new TitleRun("\n"));
                var paragraph = paragraphs[index];
                var defaults = paragraph.Element(Drawing + "pPr")?.Element(Drawing + "defRPr");
                foreach (var element in paragraph.Elements())
                {
                    if (element.Name == Drawing + "br")
                    {
                        result.Add(new TitleRun("\n"));
                        continue;
                    }
                    if (element.Name != Drawing + "r" && element.Name != Drawing + "fld")
                        continue;
                    var text = element.Element(Drawing + "t")?.Value;
                    if (string.IsNullOrEmpty(text))
                        continue;
                    result.Add(ReadRun(text, element.Element(Drawing + "rPr"), defaults, titleDefaults, theme));
                }
            }

            return result.Count > 0 && string.Concat(result.Select(run => run.Text)) == title ? result : null;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static TitleRun ReadRun(string text, XElement? properties, XElement? defaults,
        XElement? titleDefaults, WorkbookTheme theme)
    {
        string? Attribute(string name) => (string?)properties?.Attribute(name)
            ?? (string?)defaults?.Attribute(name) ?? (string?)titleDefaults?.Attribute(name);
        var size = double.TryParse(Attribute("sz"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rawSize)
            && rawSize >= 100 && rawSize <= 400000 ? rawSize / 100 : (double?)null;
        var family = (string?)(properties?.Element(Drawing + "latin") ?? defaults?.Element(Drawing + "latin")
            ?? titleDefaults?.Element(Drawing + "latin"))?.Attribute("typeface");
        XElement? Fill(XElement? source) => source?.Elements().FirstOrDefault(element =>
            element.Name == Drawing + "solidFill" || element.Name == Drawing + "noFill");
        var fill = Fill(properties) ?? Fill(defaults) ?? Fill(titleDefaults);
        return new TitleRun(text, Boolean(Attribute("b")), Boolean(Attribute("i")),
            Attribute("u") is { } underline ? underline != "none" : null,
            size, string.IsNullOrWhiteSpace(family) || family.StartsWith('+') ? null : family,
            ReadColor(fill, theme), Attribute("strike") is "sngStrike" or "dblStrike",
            int.TryParse(Attribute("baseline"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var baseline) ? baseline : 0,
            ReadOpacity(fill));
    }

    private static bool? Boolean(string? value) => value switch
    {
        "1" or "true" or "on" => true,
        "0" or "false" or "off" => false,
        _ => null
    };

    private static double ReadOpacity(XElement? fill)
    {
        if (fill?.Name == Drawing + "noFill")
            return 0;

        var color = fill?.Elements().FirstOrDefault();
        var opacity = 1d;
        if (color is null)
            return opacity;

        foreach (var transform in color.Elements())
        {
            if (!int.TryParse((string?)transform.Attribute("val"), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var raw))
                continue;
            var value = raw / 100000d;
            if (transform.Name == Drawing + "alpha") opacity = value;
            else if (transform.Name == Drawing + "alphaMod") opacity *= value;
            else if (transform.Name == Drawing + "alphaOff") opacity += value;
            opacity = Math.Clamp(opacity, 0, 1);
        }
        return opacity;
    }

    private static CellColor? ReadColor(XElement? fill, WorkbookTheme theme)
    {
        var color = fill?.Element(Drawing + "srgbClr");
        DrawingMlRgbColor rgb;
        if (color is not null)
        {
            if (!DrawingMlRgbColor.TryParseHexRgb((string?)color.Attribute("val"), out rgb))
                return null;
        }
        else
        {
            color = fill?.Element(Drawing + "schemeClr");
            var slot = (string?)color?.Attribute("val") switch
            {
                "dk1" or "tx1" => WorkbookThemeColorSlot.Dark1,
                "lt1" or "bg1" => WorkbookThemeColorSlot.Light1,
                "dk2" or "tx2" => WorkbookThemeColorSlot.Dark2,
                "lt2" or "bg2" => WorkbookThemeColorSlot.Light2,
                "accent1" => WorkbookThemeColorSlot.Accent1,
                "accent2" => WorkbookThemeColorSlot.Accent2,
                "accent3" => WorkbookThemeColorSlot.Accent3,
                "accent4" => WorkbookThemeColorSlot.Accent4,
                "accent5" => WorkbookThemeColorSlot.Accent5,
                "accent6" => WorkbookThemeColorSlot.Accent6,
                "hlink" => WorkbookThemeColorSlot.Hyperlink,
                "folHlink" => WorkbookThemeColorSlot.FollowedHyperlink,
                _ => (WorkbookThemeColorSlot?)null
            };
            if (slot is not { } resolved)
                return null;
            var baseColor = theme.ResolveColor(resolved);
            rgb = new DrawingMlRgbColor(baseColor.R, baseColor.G, baseColor.B);
        }

        // Excel commonly writes a separate luminance transform for each run. Resolve it
        // against the workbook theme before passing the color to the screen and PDF painters.
        double Percentage(string name, double fallback)
        {
            var value = (string?)color!.Element(Drawing + name)?.Attribute("val");
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var raw)
                ? Math.Clamp(raw / 100000d, -10, 10)
                : fallback;
        }
        rgb = DrawingMlColorTransform.Apply(rgb,
            lumMod: Percentage("lumMod", 1), lumOff: Percentage("lumOff", 0),
            tint: Percentage("tint", 1), shade: Percentage("shade", 1),
            satMod: Percentage("satMod", 1), hueMod: Percentage("hueMod", 1));
        return new CellColor(rgb.R, rgb.G, rgb.B);
    }

}
