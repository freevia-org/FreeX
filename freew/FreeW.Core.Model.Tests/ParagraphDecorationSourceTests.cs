using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class ParagraphDecorationSourceTests
{
    [Fact]
    public void LiteralWithSameCacheIsAnAuthoredChangeWithoutTwoColorAuthorities()
    {
        var source = WordParagraphColor.FromTheme(new("accent1", "010203", "99", "BF"));
        var literal = WordParagraphColor.Literal("#010203");
        source.Should().NotBe(literal);
        source.ColorHex.Should().Be(literal.ColorHex);
        literal.Theme.Should().BeNull();
        new Action(() => _ = new WordParagraphColor("010203", source.Theme)).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void EffectiveProjectionRetainsSourcesAndCanResolveAgainAgainstAnotherPalette()
    {
        var color = WordParagraphColor.FromTheme(new("accent1", "010203"));
        var raw = new ParagraphFormatting { Shading = new() { Background = color },
            BorderDefinition = ParagraphBorder.FromNative(new(Bottom: new() { Color = color })) };
        var paragraph = new Paragraph("text") { Formatting = raw };
        var document = new TextDocument(); document.Blocks.Add(paragraph);
        document.Theme = document.Theme with { ColorScheme = document.Theme.ColorScheme with { Accent1 = "116699" } };
        var first = ParagraphStyleCascade.Resolve(document, paragraph);
        first.ShadingColorHex.Should().Be("#116699"); first.Border!.ColorHex.Should().Be("#116699");
        first.Shading!.Background!.Theme.Should().Be(color.Theme);
        paragraph.Formatting.Should().BeSameAs(raw); color.ColorHex.Should().Be("#010203");
        paragraph.Formatting = first;
        document.Theme = document.Theme with { ColorScheme = document.Theme.ColorScheme with { Accent1 = "227744" } };
        ParagraphStyleCascade.Resolve(document, paragraph).ShadingColorHex.Should().Be("#227744");
        first.ShadingColorHex.Should().Be("#116699");
    }

    [Fact]
    public void NativePartialEdgesInheritIndividuallyWhileOffEdgesRemainPresent()
    {
        var red = new ParagraphBorderStroke { Color = WordParagraphColor.Literal("FF0000"), WidthPt = 2 };
        var inherited = ParagraphBorder.FromNative(new(Top: red, Left: red));
        var direct = ParagraphBorder.FromNative(new(Top: ParagraphBorderStroke.Nil, Bottom: red));
        var result = ParagraphBorder.Overlay(inherited, direct)!;
        result.Top.Should().BeFalse(); result.Left.Should().BeTrue(); result.Bottom.Should().BeTrue();
        result.Edges.Top!.StyleToken.Should().Be("nil"); direct.Edges.Left.Should().BeNull();
        new ParagraphFormatting { BorderDefinition = ParagraphBorder.Cleared }.Border.Should().BeNull();
    }

    [Fact]
    public void LegacyBottomOnlyCancelsEveryOtherInheritedEdge()
    {
        var authored = new ParagraphBorder("#123456", 1, BottomOnly: true);
        var result = ParagraphBorder.Overlay(new ParagraphBorder(), authored)!;
        result.BottomOnly.Should().BeTrue();
        foreach (var edge in new[] { result.Edges.Top, result.Edges.Left, result.Edges.Right, result.Edges.Between, result.Edges.Bar })
            edge!.StyleToken.Should().Be("nil");
    }

    [Fact]
    public void LiteralAdapterPreservesIndependentForegroundAndOpaquePayload()
    {
        var source = new ParagraphShading { PatternToken = "pct20", SourceXml = "<opaque/>",
            Foreground = WordParagraphColor.FromTheme(new("accent2", "040506")),
            Background = WordParagraphColor.FromTheme(new("accent1", "010203")) };
        var result = new ParagraphFormatting { Shading = source } with { ShadingColorHex = "#010203" };
        result.Shading!.Background!.Theme.Should().BeNull();
        result.Shading.Foreground.Should().BeSameAs(source.Foreground);
        result.Shading.PatternToken.Should().Be("pct20"); result.Shading.SourceXml.Should().Be("<opaque/>");
        source.Background!.Theme.Should().NotBeNull();
    }

    [Fact]
    public void UniformLiteralEditPreservesAsymmetricEdgeGeometryAndSources()
    {
        var a = new ParagraphBorderStroke { StyleToken = "double", WidthPt = 2, SpacePt = 3,
            Color = WordParagraphColor.FromTheme(new("accent1", "010203")), SourceXml = "<top/>" };
        var b = a with { StyleToken = "dotted", WidthPt = 1, SpacePt = 4, SourceXml = "<left/>" };
        var source = ParagraphBorder.FromNative(new(Top: a, Left: b, Right: ParagraphBorderStroke.Nil));
        var result = source with { ColorHex = "#010203" };
        result.Edges.Top.Should().Be(a with { Color = WordParagraphColor.Literal("010203") });
        result.Edges.Left.Should().Be(b with { Color = WordParagraphColor.Literal("010203") });
        result.Edges.Right.Should().BeSameAs(source.Edges.Right);
        a.Color!.Theme.Should().NotBeNull();
    }

    [Fact]
    public void JsonRoundtripRetainsTypedSourcesInsteadOfReauthoringLegacyProjections()
    {
        var color = WordParagraphColor.FromTheme(new("accent1", "auto", "99", "BF"));
        var source = new ParagraphFormatting
        {
            Shading = new() { PatternToken = "pct20", Background = color, Foreground = color, SourceXml = "<shd/>" },
            BorderDefinition = ParagraphBorder.FromNative(new(Bottom: new() { Color = color, WidthPt = 1, SourceXml = "<bottom/>" }), "<pBdr/>")
        };
        var copy = JsonSerializer.Deserialize<ParagraphFormatting>(JsonSerializer.Serialize(source))!;
        copy.Shading.Should().Be(source.Shading); copy.BorderDefinition.Should().Be(source.BorderDefinition);
    }

    [Fact]
    public void NilShadingCancelsInheritedBackgroundWithoutMutatingDefaults()
    {
        var source = new ParagraphFormatting { ShadingColorHex = "#010203" };
        var document = new TextDocument { DefaultParagraph = source };
        var paragraph = new Paragraph("text") { Formatting = new() { Shading = ParagraphShading.Nil } };
        document.Blocks.Add(paragraph);
        var resolved = ParagraphStyleCascade.Resolve(document, paragraph);
        resolved.ShadingColorHex.Should().BeNull(); resolved.Shading!.IsNil.Should().BeTrue();
        document.DefaultParagraph.Should().BeSameAs(source); source.ShadingColorHex.Should().Be("#010203");
    }
}
