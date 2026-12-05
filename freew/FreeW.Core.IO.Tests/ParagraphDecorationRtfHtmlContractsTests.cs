using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;

namespace FreeW.Core.IO.Tests;

/// <summary>
/// Effective paragraph-decoration interchange, not preservation of native style catalogs or every
/// pattern/edge type. Import fixtures below are standards-derived text, not Microsoft Word exports.
/// Export assertions inspect the emitted format independently of FreeW's reader.
/// </summary>
public sealed class ParagraphDecorationRtfHtmlContractsTests
{
    [Theory]
    [InlineData("rtf", "direct")]
    [InlineData("rtf", "document-default")]
    [InlineData("rtf", "based-on-style")]
    [InlineData("html", "direct")]
    [InlineData("html", "document-default")]
    [InlineData("html", "based-on-style")]
    public void ExportWritesEffectiveFillAndNamedEdgesSeparatelyFromRunHighlight(string format, string origin)
    {
        var (document, paragraph) = Source(origin);
        var before = Snapshot(document);
        var effective = ParagraphStyleCascade.Resolve(document, paragraph);
        AssertDecoration(effective, "#116699", "#778899");
        var authored = origin == "direct" ? paragraph.Formatting
            : origin == "document-default" ? document.DefaultParagraph : document.Styles["DecorationBase"].Paragraph;
        authored.Shading!.Background!.ColorHex.Should().Be("#010203");
        authored.BorderDefinition!.Edges.Bottom!.Color!.ColorHex.Should().Be("#070809");
        if (origin != "direct")
        {
            paragraph.Formatting.Shading.Should().BeNull("this is an inherited positive, not direct formatting");
            paragraph.Formatting.BorderDefinition.Should().BeNull();
        }
        Snapshot(document).Should().Be(before);

        try
        {
            using var stream = new MemoryStream();
            if (format == "rtf") RtfWriter.Write(document, stream);
            else new HtmlFileAdapter().Save(document, stream);
            var text = (format == "rtf" ? Encoding.ASCII : Encoding.UTF8).GetString(stream.ToArray());
            if (format == "rtf") AssertRtfExport(text);
            else AssertHtmlExport(text);
        }
        finally
        {
            Snapshot(document).Should().Be(before,
                "export must not replace raw theme fallback tokens, defaults, styles or runs with resolved RGB");
        }
    }

    [Theory]
    [InlineData("rtf", false)]
    [InlineData("html", false)]
    [InlineData("rtf", true)]
    [InlineData("html", true)]
    public void IndependentImportKeepsParagraphFillAndEdgeOverridesApartFromRunAndSiblingState(
        string format, bool explicitOff)
    {
        var text = format == "rtf" ? RtfFixture(explicitOff) : HtmlFixture(explicitOff);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        var document = format == "rtf" ? RtfReader.Read(stream) : HtmlFileAdapter.LoadHtml(text, static _ => null);
        var decorated = document.Blocks.OfType<Paragraph>().Single(p => p.PlainText.Contains("DECORATED", StringComparison.Ordinal));
        var target = document.Blocks.OfType<Paragraph>().Single(p => p.PlainText.Contains("TARGET", StringComparison.Ordinal));
        var sibling = document.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "PLAIN_SIBLING");

        decorated.Runs.Where(r => r.Text.Contains("DECORATED", StringComparison.Ordinal))
            .Should().ContainSingle().Which.Formatting.HighlightColorHex.Should().Be("#FFFF00");
        decorated.Formatting.KeepWithNext.Should().BeTrue();
        (sibling.Formatting.Shading?.Background?.ColorHex).Should().BeNull();
        (sibling.Formatting.BorderDefinition?.HasVisibleEdges).Should().NotBe(true);
        sibling.Runs.Should().OnlyContain(r => r.Formatting.HighlightColorHex == null,
            "a following plain paragraph must not inherit either paragraph fill or character highlighting");
        AssertDecoration(decorated.Formatting, "#116699", "#778899");

        if (!explicitOff)
        {
            AssertDecoration(target.Formatting, "#116699", "#778899");
            if (format == "html")
            {
                target.Formatting.BorderDefinition!.Edges.Left!.StyleToken.Should().Be("single");
                target.Formatting.BorderDefinition.Edges.Left.Color!.ColorHex.Should().Be("#FF0000",
                    "the earlier border shorthand still applies to an edge not overridden later");
            }
        }
        else
        {
            AssertOff(target.Formatting);
            document.DefaultParagraph = Decoration();
            AssertOff(ParagraphStyleCascade.Resolve(document, target));
        }
        target.Runs.Should().OnlyContain(r => r.Formatting.HighlightColorHex == null,
            "the target's paragraph fill is not a request to highlight its characters");
    }

    private static void AssertRtfExport(string rtf)
    {
        rtf.Should().StartWith(@"{\rtf1");
        var paragraph = Regex.Match(rtf, @"\\pard\b.*?\\par\b", RegexOptions.Singleline).Value;
        paragraph.Should().Contain("DECORATED_TARGET").And.Contain(@"\keepn");
        paragraph.Should().MatchRegex(@"\\b\b").And.MatchRegex(@"\\i\b");
        var colors = RtfColors(rtf);
        RtfColorFor(paragraph, "highlight", colors).Should().Be("#FFFF00");
        RtfColorFor(paragraph, "cbpat", colors).Should().Be("#116699",
            "paragraph background uses its effective palette colour, independently of run highlight");
        paragraph.Should().MatchRegex(@"\\shading0\b");
        var top = RtfEdge(paragraph, "brdrt");
        top.Should().MatchRegex(@"\\brdrnone\b", "RTF specifies brdrnone, not an invented brdrnil keyword");
        var bottom = RtfEdge(paragraph, "brdrb");
        bottom.Should().MatchRegex(@"\\brdrdb\b");
        bottom.Should().MatchRegex(@"\\brdrw25\b", "1.25pt is 25 twips");
        bottom.Should().MatchRegex(@"\\brsp40\b", "2pt paragraph-border spacing is 40 twips");
        RtfColorFor(bottom, "brdrcf", colors).Should().Be("#778899");
    }

    private static void AssertHtmlExport(string html)
    {
        var dom = new HtmlParser().ParseDocument(html);
        var paragraph = dom.QuerySelectorAll("p").Single(p => p.TextContent.Contains("DECORATED_TARGET", StringComparison.Ordinal));
        var css = Declarations(paragraph.GetAttribute("style"));
        css.GetValueOrDefault("break-after").Should().Be("avoid");
        var highlighted = paragraph.QuerySelectorAll("span").Single(s => s.TextContent == "DECORATED_TARGET");
        highlighted.QuerySelector("strong")!.TextContent.Should().Be("DECORATED_TARGET");
        paragraph.QuerySelector("em")!.TextContent.Should().Be(" italic");
        Declarations(highlighted.GetAttribute("style")).GetValueOrDefault("background-color").Should().Be("#ffff00");
        css.GetValueOrDefault("background-color").Should().Be("#116699");
        CssEdge(css, "top", "style").Should().Be("none");
        CssEdge(css, "bottom", "style").Should().Be("double");
        CssEdge(css, "bottom", "width").Should().Be("1.25pt");
        CssEdge(css, "bottom", "color").Should().Be("#778899");
        paragraph.GetAttribute("style").Should().NotContain("010203").And.NotContain("070809");
    }

    private static (TextDocument, Paragraph) Source(string origin)
    {
        var document = new TextDocument();
        document.Theme = document.Theme with
        { ColorScheme = document.Theme.ColorScheme with { Accent1 = "116699", Accent3 = "778899" } };
        if (origin == "document-default") document.DefaultParagraph = Decoration();
        if (origin == "based-on-style")
        {
            document.Styles.Add("DecorationBase", new DocumentStyle
            { Id = "DecorationBase", Name = "Decoration base", Paragraph = Decoration() });
            document.Styles.Add("DecorationDerived", new DocumentStyle
            { Id = "DecorationDerived", Name = "Decoration derived", BasedOnStyleId = "DecorationBase" });
        }
        var paragraph = new Paragraph
        {
            StyleId = origin == "based-on-style" ? "DecorationDerived" : null,
            Formatting = origin == "direct" ? Decoration() : ParagraphFormatting.Default,
        };
        paragraph.Runs.Add(new Run("DECORATED_TARGET", RunFormatting.Default with { Bold = true, HighlightColorHex = "#FFFF00" }));
        paragraph.Runs.Add(new Run(" italic", RunFormatting.Default with { Italic = true }));
        document.Blocks.Add(paragraph); document.Blocks.Add(new Paragraph("PLAIN_SIBLING"));
        return (document, paragraph);
    }

    private static ParagraphFormatting Decoration() => new()
    {
        KeepWithNext = true, KeepWithNextIsSet = true,
        Shading = new() { PatternToken = "clear", Background = WordParagraphColor.FromTheme(new("accent1", "010203")) },
        BorderDefinition = ParagraphBorder.FromNative(new(Top: ParagraphBorderStroke.Nil,
            Bottom: new() { StyleToken = "double", WidthPt = 1.25, SpacePt = 2,
                Color = WordParagraphColor.FromTheme(new("accent3", "070809")) })),
    };

    private static void AssertDecoration(ParagraphFormatting formatting, string background, string border)
    {
        formatting.Shading.Should().NotBeNull(); formatting.Shading!.IsNil.Should().BeFalse();
        formatting.Shading.Background!.ColorHex.Should().Be(background);
        formatting.BorderDefinition.Should().NotBeNull();
        var edges = formatting.BorderDefinition!.Edges;
        edges.Top.Should().NotBeNull(); edges.Top!.IsVisible.Should().BeFalse();
        edges.Bottom.Should().NotBeNull(); edges.Bottom!.StyleToken.Should().Be("double");
        edges.Bottom.WidthPt.Should().Be(1.25); edges.Bottom.Color!.ColorHex.Should().Be(border);
    }

    private static void AssertOff(ParagraphFormatting formatting)
    {
        formatting.Shading.Should().NotBeNull("explicit transparent/automatic fill must remain an override of later defaults");
        (formatting.Shading!.Background?.ColorHex).Should().BeNull();
        formatting.BorderDefinition.Should().NotBeNull();
        formatting.BorderDefinition!.Edges.Top.Should().NotBeNull();
        formatting.BorderDefinition.Edges.Bottom.Should().NotBeNull();
        formatting.BorderDefinition.Edges.Top!.IsVisible.Should().BeFalse();
        formatting.BorderDefinition.Edges.Bottom!.IsVisible.Should().BeFalse();
    }

    // Independent text fixtures follow the Microsoft-authored RTF paragraph-border/shading grammar:
    // https://latex2rtf.sourceforge.net/rtfspec_7.html (Paragraph Borders and Paragraph Shading).
    // Colour table: 0 automatic, 1 paragraph background, 2 bottom border, 3 character highlight.
    private static string RtfFixture(bool explicitOff)
    {
        const string decoration = @"\keepn\brdrt\brdrnone\brdrb\brdrdb\brdrw25\brsp40\brdrcf2\shading0\cfpat0\cbpat1";
        var target = explicitOff ? @"\brdrt\brdrnone\brdrb\brdrnone\shading0\cfpat0\cbpat0" : decoration;
        return @"{\rtf1\ansi{\colortbl;\red17\green102\blue153;\red119\green136\blue153;\red255\green255\blue0;}"
            + @"\pard" + decoration + @" {\highlight3 DECORATED}\par"
            + @"\pard" + target + @" TARGET\par\pard PLAIN_SIBLING\par}";
    }

    // Independent CSS2.2 declarations, not output of HtmlFileAdapter or Word. Later shorthand resets
    // earlier edge longhands; later edge longhands override the earlier shorthand, in source order.
    // https://www.w3.org/TR/CSS22/box.html and https://www.w3.org/TR/CSS22/colors.html
    private static string HtmlFixture(bool explicitOff)
    {
        const string decoration = "background-color:#116699; border:3pt solid #FF0000; border-top:none; border-bottom:1.25pt double #778899;";
        var target = decoration + (explicitOff ? "border:none; background-color:transparent;" : "");
        return "<!doctype html><html><body><p style=\"" + decoration + "break-after:avoid;\">"
            + "<span style=\"background-color:#FFFF00\">DECORATED</span></p><p style=\"" + target
            + "\">TARGET</p><p>PLAIN_SIBLING</p></body></html>";
    }

    private static string[] RtfColors(string rtf)
    {
        var table = Regex.Match(rtf, @"\{\\colortbl(?<table>[^{}]*)\}").Groups["table"].Value;
        table.Should().NotBeEmpty();
        return table.Split(';').Select(entry =>
        {
            var rgb = Regex.Match(entry, @"\\red(?<r>\d+)\\green(?<g>\d+)\\blue(?<b>\d+)");
            return rgb.Success ? "#" + string.Concat(new[] { "r", "g", "b" }.Select(channel =>
                int.Parse(rgb.Groups[channel].Value, CultureInfo.InvariantCulture).ToString("X2", CultureInfo.InvariantCulture))) : "auto";
        }).ToArray();
    }

    private static string RtfColorFor(string text, string control, string[] colors)
    {
        var match = Regex.Match(text, @"\\" + control + @"(?<index>\d+)\b");
        match.Success.Should().BeTrue($"the emitted paragraph must contain the {control} colour-table reference");
        var index = int.Parse(match.Groups["index"].Value, CultureInfo.InvariantCulture);
        index.Should().BeLessThan(colors.Length); return colors[index];
    }

    private static string RtfEdge(string paragraph, string edge)
    {
        var match = Regex.Match(paragraph, @"\\" + edge + @"\b(?<edge>.*?)(?=\\(?:brdrt|brdrb|brdrl|brdrr|brdrbtw|brdrbar|box)\b|$)", RegexOptions.Singleline);
        match.Success.Should().BeTrue($"the named {edge} paragraph edge must be emitted");
        return match.Groups["edge"].Value;
    }

    // Only inspects the writer's declarations; it deliberately does not call FreeW's CSS reader.
    private static Dictionary<string, string> Declarations(string? style) => (style ?? "").Split(';')
        .Where(value => value.Contains(':')).Select(value => value.Split(':', 2))
        .GroupBy(pair => pair[0].Trim().ToLowerInvariant()).ToDictionary(group => group.Key, group => group.Last()[1].Trim().ToLowerInvariant());

    private static string? CssEdge(Dictionary<string, string> css, string edge, string component)
    {
        if (css.TryGetValue($"border-{edge}-{component}", out var value)) return value;
        if (!css.TryGetValue($"border-{edge}", out var shorthand)) return null;
        return shorthand.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(token => component switch
        {
            "style" => token is "none" or "double" or "solid",
            "width" => token.EndsWith("pt", StringComparison.Ordinal),
            "color" => token.StartsWith('#'),
            _ => false,
        });
    }

    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { document.DefaultParagraph, document.DefaultRun, document.Theme, document.Styles, Blocks = document.Blocks.Cast<object>().ToArray() });
}
