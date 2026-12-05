using System.Globalization;
using System.Text;
using FreeW.Core.Model;

namespace FreeW.Core.IO;

/// <summary>
/// Inline paragraph fills and four CSS box edges. This is separate from character background/highlight
/// and deliberately does not claim a stylesheet cascade, CSS images/patterns, or paragraph-border gaps.
/// </summary>
internal static class HtmlParagraphDecorations
{
    private static readonly string[] Sides = ["top", "right", "bottom", "left"];

    public static ParagraphFormatting Read(ParagraphFormatting formatting, string? style)
    {
        // Keep duplicate declarations and their order: a later shorthand resets earlier longhands.
        foreach (var (property, value) in Free.Shared.IO.CssInlineDeclarations.Enumerate(style))
        {
            if (property == "background-color")
            {
                if (value.Equals("transparent", StringComparison.OrdinalIgnoreCase))
                    formatting = formatting with { Shading = ParagraphShading.Nil };
                else if (HtmlCssFormatting.TryParseColor(value, out var hex))
                    formatting = formatting with
                    { Shading = new ParagraphShading { PatternToken = "clear", Background = WordParagraphColor.Literal(hex) } };
                continue;
            }
            if (property == "border")
            {
                if (TryShorthand(value, out var edge))
                    foreach (var side in Sides) formatting = SetEdge(formatting, side, _ => edge);
                continue;
            }
            if (!property.StartsWith("border-", StringComparison.Ordinal)) continue;
            var suffix = property[7..];
            if (Sides.Contains(suffix))
            {
                if (TryShorthand(value, out var edge)) formatting = SetEdge(formatting, suffix, _ => edge);
                continue;
            }
            if (suffix is "width" or "style" or "color")
            {
                var values = Tokens(value).ToArray();
                if (values.Length is < 1 or > 4 || values.Any(token => !TryComponent(suffix, token, out _))) continue;
                for (var index = 0; index < Sides.Length; index++)
                {
                    var token = values[index switch { 0 => 0, 1 => values.Length > 1 ? 1 : 0,
                        2 => values.Length > 2 ? 2 : 0, _ => values.Length > 3 ? 3 : values.Length > 1 ? 1 : 0 }];
                    TryComponent(suffix, token, out var component);
                    formatting = SetEdge(formatting, Sides[index], old => ApplyComponent(old, suffix, component));
                }
                continue;
            }
            var dash = suffix.IndexOf('-');
            if (dash <= 0 || !Sides.Contains(suffix[..dash])) continue;
            var field = suffix[(dash + 1)..];
            if (TryComponent(field, value, out var direct))
                formatting = SetEdge(formatting, suffix[..dash], old => ApplyComponent(old, field, direct));
        }
        return formatting;
    }

    public static string Write(ParagraphFormatting formatting)
    {
        var css = new StringBuilder();
        if (formatting.Shading is { } shading)
        {
            if (shading.IsNil) Append("background-color", "transparent");
            else if ((shading.PatternToken is null or "clear") && shading.Background?.ColorHex is { } background)
                Append("background-color", background);
            else if (shading.PatternToken == "solid" && shading.Foreground?.ColorHex is { } foreground)
                Append("background-color", foreground);
        }
        if (formatting.BorderDefinition is { } border)
        {
            Edge("top", border.Edges.Top); Edge("right", border.Edges.Right);
            Edge("bottom", border.Edges.Bottom); Edge("left", border.Edges.Left);
        }
        return css.ToString();

        void Append(string property, string value)
        {
            if (css.Length > 0) css.Append(' ');
            css.Append(property).Append(": ").Append(value).Append(';');
        }
        void Edge(string side, ParagraphBorderStroke? edge)
        {
            if (edge is null) return;
            if (!edge.IsVisible) { Append("border-" + side, "none"); return; }
            var style = edge.StyleToken switch
            { "single" => "solid", "double" => "double", "dotted" => "dotted", "dashed" => "dashed", _ => null };
            if (style is null) return;
            var value = new StringBuilder();
            if (edge.WidthPt is { } width && double.IsFinite(width) && width >= 0)
                value.Append(width.ToString("0.##", CultureInfo.InvariantCulture)).Append("pt ");
            value.Append(style);
            if (edge.Color?.ColorHex is { } color) value.Append(' ').Append(color);
            Append("border-" + side, value.ToString());
        }
    }

    private static ParagraphFormatting SetEdge(ParagraphFormatting formatting, string side,
        Func<ParagraphBorderStroke, ParagraphBorderStroke> transform)
    {
        var edges = formatting.BorderDefinition?.Edges ?? new ParagraphBorderEdges();
        ParagraphBorderStroke Update(ParagraphBorderStroke? old) => transform(old ?? new ParagraphBorderStroke { StyleToken = "none" });
        edges = side switch
        {
            "top" => edges with { Top = Update(edges.Top) }, "right" => edges with { Right = Update(edges.Right) },
            "bottom" => edges with { Bottom = Update(edges.Bottom) }, "left" => edges with { Left = Update(edges.Left) },
            _ => edges,
        };
        return formatting with { BorderDefinition = ParagraphBorder.FromNative(edges) };
    }

    private static bool TryShorthand(string value, out ParagraphBorderStroke edge)
    {
        // CSS border shorthand resets unspecified components to their initial values, not the old edge.
        edge = new ParagraphBorderStroke { StyleToken = "none" };
        var seen = new HashSet<string>();
        foreach (var token in Tokens(value))
        {
            var field = TryComponent("style", token, out var component) ? "style"
                : TryComponent("width", token, out component) ? "width"
                : TryComponent("color", token, out component) ? "color" : null;
            if (field is null || !seen.Add(field)) return false;
            edge = ApplyComponent(edge, field, component);
        }
        return seen.Count > 0;
    }

    private static bool TryComponent(string field, string value, out object? component)
    {
        component = null;
        if (field == "style")
        {
            component = value.Trim().ToLowerInvariant() switch
            { "none" or "hidden" => "none", "solid" => "single", "double" => "double", "dotted" => "dotted", "dashed" => "dashed", _ => null };
            return component is not null;
        }
        if (field == "width" && HtmlCssFormatting.TryParseLengthPt(value, out var width) && width >= 0)
        { component = width; return true; }
        if (field == "color")
        {
            if (value.Equals("currentColor", StringComparison.OrdinalIgnoreCase))
            { component = WordParagraphColor.Literal("auto"); return true; }
            if (HtmlCssFormatting.TryParseColor(value, out var color))
            { component = WordParagraphColor.Literal(color); return true; }
        }
        return false;
    }

    private static ParagraphBorderStroke ApplyComponent(ParagraphBorderStroke edge, string field, object? component) => field switch
    {
        "style" => edge with { StyleToken = (string)component! }, "width" => edge with { WidthPt = (double)component! },
        "color" => edge with { Color = (WordParagraphColor)component! }, _ => edge,
    };

    private static IEnumerable<string> Tokens(string value)
    {
        var depth = 0; var start = 0;
        for (var index = 0; index <= value.Length; index++)
        {
            if (index < value.Length)
            {
                if (value[index] == '(') depth++;
                else if (value[index] == ')') depth--;
                if (!char.IsWhiteSpace(value[index]) || depth != 0) continue;
            }
            if (index > start) yield return value[start..index];
            start = index + 1;
        }
    }
}
