using System.Globalization;
using System.Xml.Linq;
using FreeW.Core.Model;
using static FreeW.Core.IO.Ooxml;

namespace FreeW.Core.IO;

public static partial class DocxWriter
{
    private static XElement DecorationSource(string? xml, string name)
    {
        var element = xml is null ? new XElement(W + name) : XElement.Parse(xml, LoadOptions.PreserveWhitespace);
        element.Name = W + name;
        return element;
    }

    private static void WriteParagraphColor(XElement element, WordParagraphColor? color,
        string fallback, string theme, string tint, string shade)
    {
        var source = color?.Theme;
        var token = source?.ValueToken ?? color?.LiteralToken;
        element.SetAttributeValue(W + fallback, string.IsNullOrEmpty(token) ? null : token.TrimStart('#'));
        element.SetAttributeValue(W + theme, source?.ThemeToken);
        element.SetAttributeValue(W + tint, source?.TintHex);
        element.SetAttributeValue(W + shade, source?.ShadeHex);
    }

    private static XElement BuildParagraphShading(ParagraphShading shading)
    {
        var element = DecorationSource(shading.SourceXml, "shd");
        element.SetAttributeValue(W + "val", shading.PatternToken);
        WriteParagraphColor(element, shading.Foreground, "color", "themeColor", "themeTint", "themeShade");
        WriteParagraphColor(element, shading.Background, "fill", "themeFill", "themeFillTint", "themeFillShade");
        return element;
    }

    private static XElement BuildParagraphBorder(ParagraphBorder border)
    {
        var element = DecorationSource(border.SourceXml, "pBdr");
        var edges = border.Edges;
        var values = new[] { ("top", edges.Top), ("left", edges.Left), ("bottom", edges.Bottom),
            ("right", edges.Right), ("between", edges.Between), ("bar", edges.Bar) };
        // Replace only known named edges; unrelated native children/attributes keep their payload.
        foreach (var (name, stroke) in values)
        {
            var existing = element.Elements(W + name).ToArray();
            var output = stroke is null ? null : BuildParagraphBorderStroke(name, stroke);
            if (existing.Length != 0)
            {
                if (output is not null) existing[0].AddBeforeSelf(output);
                foreach (var old in existing) old.Remove();
            }
            else if (output is not null)
            {
                var following = values.SkipWhile(pair => pair.Item1 != name).Skip(1).Select(pair => W + pair.Item1).ToHashSet();
                if (element.Elements().FirstOrDefault(child => following.Contains(child.Name)) is { } next)
                    next.AddBeforeSelf(output);
                else element.Add(output);
            }
        }
        return element;
    }

    private static XElement BuildParagraphBorderStroke(string name, ParagraphBorderStroke stroke)
    {
        var element = DecorationSource(stroke.SourceXml, name);
        element.SetAttributeValue(W + "val", stroke.StyleToken);
        Number("sz", stroke.WidthPt is { } width ? width * 8 : null);
        Number("space", stroke.SpacePt);
        Flag("shadow", stroke.Shadow); Flag("frame", stroke.Frame);
        WriteParagraphColor(element, stroke.Color, "color", "themeColor", "themeTint", "themeShade");
        return element;

        void Number(string attribute, double? value)
        {
            // Preserve unedited lexical spelling as well as native absence.
            var encoded = value is { } number ? (long?)BoundedInt(number) : null;
            if (encoded is { } integer && long.TryParse((string?)element.Attribute(W + attribute),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out var original) && original == integer) return;
            element.SetAttributeValue(W + attribute, encoded?.ToString(CultureInfo.InvariantCulture));
        }
        void Flag(string attribute, bool? value)
        {
            if (value is { } flag && element.Attribute(W + attribute) is { } original
                && (original.Value is not ("0" or "false" or "off")) == flag) return;
            element.SetAttributeValue(W + attribute, value is null ? null : value.Value ? "1" : "0");
        }
    }
}
