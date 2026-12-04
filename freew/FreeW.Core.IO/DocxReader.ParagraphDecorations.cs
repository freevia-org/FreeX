using System.Globalization;
using System.Xml.Linq;
using FreeW.Core.Model;
using static FreeW.Core.IO.Ooxml;

namespace FreeW.Core.IO;

public static partial class DocxReader
{
    private static WordParagraphColor? ReadParagraphColor(XElement element, string fallback, string theme, string tint, string shade)
    {
        var token = (string?)element.Attribute(W + fallback);
        var reference = (string?)element.Attribute(W + theme);
        return reference is not null
            ? WordParagraphColor.FromTheme(new(reference, token ?? "", (string?)element.Attribute(W + tint), (string?)element.Attribute(W + shade)))
            : token is null ? null : WordParagraphColor.Literal(token);
    }

    private static ParagraphShading? ReadParagraphShading(XElement? element) => element is null ? null : new()
    {
        PatternToken = (string?)element.Attribute(W + "val"),
        Foreground = ReadParagraphColor(element, "color", "themeColor", "themeTint", "themeShade"),
        Background = ReadParagraphColor(element, "fill", "themeFill", "themeFillTint", "themeFillShade"),
        SourceXml = element.ToString(SaveOptions.DisableFormatting),
    };

    private static ParagraphBorderStroke? ReadParagraphBorderStroke(XElement? element)
    {
        if (element is null) return null;
        double? Number(string name, double divisor) => double.TryParse((string?)element.Attribute(W + name),
            NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value / divisor : null;
        bool? Flag(string name) => element.Attribute(W + name) is { } attribute
            ? attribute.Value is not ("0" or "false" or "off") : null;
        return new()
        {
            StyleToken = (string?)element.Attribute(W + "val"), WidthPt = Number("sz", 8), SpacePt = Number("space", 1),
            Shadow = Flag("shadow"), Frame = Flag("frame"),
            Color = ReadParagraphColor(element, "color", "themeColor", "themeTint", "themeShade"),
            SourceXml = element.ToString(SaveOptions.DisableFormatting),
        };
    }
}
