using System.Xml;
using System.Xml.Linq;

namespace FreeW.Core.Model;

internal sealed partial class QuickPartResourceDelta
{
    private static readonly XNamespace Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static XElement ReadTableStyle(string xml)
    {
        using var input = new StringReader(xml);
        using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XElement.Load(reader, LoadOptions.PreserveWhitespace);
    }
    private static string? RemapTableStyle(string? xml, IReadOnlyDictionary<string, string> map)
    {
        if (xml is null) return null;
        var element = ReadTableStyle(xml);
        element.Attribute(Word + "default")?.Remove();
        if (element.Attribute(Word + "styleId") is { } own && map.TryGetValue(own.Value, out var id)) own.Value = id;
        foreach (var reference in element.Descendants().Where(e => e.Name == Word + "basedOn" || e.Name == Word + "next"
            || e.Name == Word + "link" || e.Name == Word + "pStyle" || e.Name == Word + "rStyle")
            .Select(e => e.Attribute(Word + "val")).OfType<XAttribute>())
            if (map.TryGetValue(reference.Value, out var mapped)) reference.Value = mapped;
        return element.ToString(SaveOptions.DisableFormatting);
    }

    private static IEnumerable<string?> StyleDependencies(DocumentStyle style)
    {
        yield return style.BasedOnStyleId; yield return style.NextStyleId; yield return style.LinkedStyleId;
        if (style.PreservedTableStyleXml is not { } xml) yield break;
        foreach (var reference in ReadTableStyle(xml).Descendants().Where(e => e.Name == Word + "pStyle" || e.Name == Word + "rStyle"))
            yield return (string?)reference.Attribute(Word + "val");
    }

    // Theme linkage remains raw in the immutable fragment. Imported table definitions must not
    // acquire another document's palette or theme font slots when Word opens the saved result.
    private static bool TryTableStyleDefinitions(TextDocument source, out Dictionary<string, DocumentStyle> result,
        out string? refusal)
    {
        result = new(StringComparer.Ordinal); refusal = null;
        foreach (var pair in source.Styles)
        {
            var style = pair.Value;
            if (style.PreservedTableStyleXml is not { } raw) { result.Add(pair.Key, style); continue; }
            var xml = ReadTableStyle(raw); var changed = false;
            // The retained Word HSL quantization control is unresolved. A cached RGB is not
            // authority to project a transformed source theme color into a new document.
            if (xml.DescendantsAndSelf().Attributes().Any(attribute => attribute.Name == Word + "themeTint"
                || attribute.Name == Word + "themeShade" || attribute.Name == Word + "themeFillTint"
                || attribute.Name == Word + "themeFillShade"))
            { refusal = "Transformed table-style theme colors need verified source quantization."; return false; }
            foreach (var element in xml.DescendantsAndSelf())
            {
                foreach (var (themeName, literalName, tintName, shadeName) in new[]
                {
                    ("themeColor", element.Name == Word + "color" ? "val" : "color", "themeTint", "themeShade"),
                    ("themeFill", "fill", "themeFillTint", "themeFillShade")
                })
                {
                    if (element.Attribute(Word + themeName) is not { } theme) continue;
                    if (theme.Value is not ("dark1" or "dk1" or "text1" or "tx1" or "light1" or "lt1" or "background1" or "bg1"
                        or "dark2" or "dk2" or "text2" or "tx2" or "light2" or "lt2" or "background2" or "bg2"
                        or "accent1" or "accent2" or "accent3" or "accent4" or "accent5" or "accent6"
                        or "hyperlink" or "hlink" or "followedHyperlink" or "folHlink")
                        || new[] { (string?)element.Attribute(Word + tintName), (string?)element.Attribute(Word + shadeName) }
                            .Any(token => token is not null && (token.Length != 2 || !token.All(Uri.IsHexDigit))))
                    { refusal = "A table-style theme transform has no known source interpretation."; return false; }
                    var value = new WordThemeColor(theme.Value, (string?)element.Attribute(Word + literalName) ?? "auto",
                        (string?)element.Attribute(Word + tintName), (string?)element.Attribute(Word + shadeName));
                    var color = WordParagraphColor.FromTheme(value).Project(source.Theme.ColorScheme).ColorHex;
                    if (color is null)
                    { refusal = "A table-style theme color has no captured source value."; return false; }
                    changed = true; element.SetAttributeValue(Word + literalName, color.TrimStart('#'));
                    theme.Remove(); element.Attribute(Word + tintName)?.Remove(); element.Attribute(Word + shadeName)?.Remove();
                }
                if (element.Name != Word + "rFonts") continue;
                foreach (var (themeName, literalName) in new[] { ("asciiTheme", "ascii"), ("hAnsiTheme", "hAnsi"),
                    ("eastAsiaTheme", "eastAsia"), ("cstheme", "cs"), ("csTheme", "cs") })
                {
                    if (element.Attribute(Word + themeName) is not { } token) continue;
                    var font = ThemeFontTokenResolver.Resolve(token.Value, source);
                    if (font is null)
                    { refusal = "A table-style theme font has no captured source program."; return false; }
                    // Same-element literal/theme precedence is not inferred from a cached font.
                    // Equal pairs and theme-only values have one unambiguous source name.
                    if (element.Attribute(Word + literalName) is { } literal
                        && !string.Equals(literal.Value, font, StringComparison.OrdinalIgnoreCase))
                    { refusal = "Conflicting table-style literal and theme fonts need verified source precedence."; return false; }
                    changed = true; element.SetAttributeValue(Word + literalName, font); token.Remove();
                }
            }
            result.Add(pair.Key, changed ? new DocumentStyle(style) { PreservedTableStyleXml = xml.ToString(SaveOptions.DisableFormatting) } : style);
        }
        return true;
    }
}
