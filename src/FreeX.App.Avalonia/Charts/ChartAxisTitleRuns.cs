using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Charts;

/// <summary>Reads the rich text retained for an axis title when it still matches the displayed title.</summary>
internal static class ChartAxisTitleRuns
{
    private static readonly XNamespace Chart = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";

    internal sealed record TitleRun(string Text, bool? Bold = null, bool? Italic = null,
        bool? Underline = null, double? FontSize = null, string? FontFamily = null, CellColor? Color = null,
        bool Strike = false, int Baseline = 0);

    internal static IReadOnlyList<TitleRun>? Read(string? xml, string title, WorkbookTheme theme)
    {
        if (string.IsNullOrWhiteSpace(xml))
            return null;

        try
        {
            var root = XElement.Parse(xml);
            var tx = root.Element(Chart + "tx");
            // Linked titles can change after the cached XML was read.
            if (tx?.Element(Chart + "strRef") is not null || tx?.Element(Chart + "rich") is not { } rich)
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
                    var properties = element.Element(Drawing + "rPr");
                    string? Attribute(string name) => (string?)properties?.Attribute(name) ?? (string?)defaults?.Attribute(name);
                    var size = double.TryParse(Attribute("sz"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rawSize)
                        && rawSize >= 100 && rawSize <= 400000 ? rawSize / 100 : (double?)null;
                    var family = (string?)(properties?.Element(Drawing + "latin") ?? defaults?.Element(Drawing + "latin"))?.Attribute("typeface");
                    var fill = properties?.Element(Drawing + "solidFill") ?? defaults?.Element(Drawing + "solidFill");
                    result.Add(new TitleRun(text, Boolean(Attribute("b")), Boolean(Attribute("i")),
                        Attribute("u") is { } underline ? underline != "none" : null,
                        size, string.IsNullOrWhiteSpace(family) || family.StartsWith('+') ? null : family,
                        ReadColor(fill, theme),
                        Attribute("strike") is "sngStrike" or "dblStrike",
                        int.TryParse(Attribute("baseline"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var baseline) ? baseline : 0));
                }
            }

            return result.Count > 0 && string.Concat(result.Select(run => run.Text)) == title ? result : null;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static bool? Boolean(string? value) => value switch
    {
        "1" or "true" or "on" => true,
        "0" or "false" or "off" => false,
        _ => null
    };

    private static CellColor? ReadColor(XElement? fill, WorkbookTheme theme)
    {
        if (fill?.Element(Drawing + "srgbClr") is { } rgb &&
            uint.TryParse((string?)rgb.Attribute("val"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) &&
            ((string?)rgb.Attribute("val"))?.Length == 6 && !rgb.HasElements)
            return new CellColor((byte)(value >> 16), (byte)(value >> 8), (byte)value);

        var scheme = fill?.Element(Drawing + "schemeClr");
        var slot = (string?)scheme?.Attribute("val") switch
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
        return slot is { } resolved && scheme is { HasElements: false } ? theme.ResolveColor(resolved) : null;
    }

    internal static void Apply(TextBlock block, IReadOnlyList<TitleRun> runs, double scale)
    {
        foreach (var item in runs)
        {
            var run = new Run(item.Text);
            if (item.Bold is { } bold) run.FontWeight = bold ? FontWeight.Bold : FontWeight.Normal;
            if (item.Italic is { } italic) run.FontStyle = italic ? FontStyle.Italic : FontStyle.Normal;
            if (item.Underline == true && item.Strike)
            {
                var decorations = new TextDecorationCollection();
                foreach (var decoration in TextDecorations.Underline) decorations.Add(decoration);
                foreach (var decoration in TextDecorations.Strikethrough) decorations.Add(decoration);
                run.TextDecorations = decorations;
            }
            else if (item.Underline == true) run.TextDecorations = TextDecorations.Underline;
            else if (item.Strike) run.TextDecorations = TextDecorations.Strikethrough;
            if (item.Baseline != 0)
                run.BaselineAlignment = item.Baseline > 0 ? BaselineAlignment.Superscript : BaselineAlignment.Subscript;
            if (item.FontSize is { } size) run.FontSize = size * scale;
            if (item.FontFamily is { } family) run.FontFamily = new FontFamily(family);
            if (item.Color is { } color)
                run.Foreground = new SolidColorBrush(global::Avalonia.Media.Color.FromRgb(color.R, color.G, color.B));
            block.Inlines!.Add(run);
        }
    }
}
