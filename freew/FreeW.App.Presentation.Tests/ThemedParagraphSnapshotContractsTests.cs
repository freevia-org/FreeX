using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;

namespace FreeW.App.Presentation.Tests;

public sealed class ThemedParagraphSnapshotContractsTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Extension = "urn:freew:test:effective-format";

    [Fact]
    public void EffectiveJsonRoundtripRetainsAuthoredSourcesAndReprojectsAgainstTheDestinationPalette()
    {
        var source = Source(); var before = Snapshot(source);
        var effective = DocumentFormattingProbePlanner.Resolve(source, source.Paragraphs.Single(), 0).Paragraph;
        AssertAppearance(effective, "#116699", "#224466", "#778899");

        var restored = JsonSerializer.Deserialize<ParagraphFormatting>(JsonSerializer.Serialize(effective))!;

        AssertAuthoredSources(restored);
        restored.Shading!.Background!.ColorHex.Should().Be("#010203", "JSON must not restore the private effective RGB cache as authored data");
        restored.BorderDefinition!.Edges.Bottom!.Color!.ColorHex.Should().Be("#070809");
        var target = Target(); target.Paragraphs.Single().Formatting = restored;
        var targetBefore = Snapshot(target);
        AssertAppearance(ParagraphStyleCascade.Resolve(target, target.Paragraphs.Single()), "#AABBCC", "#CCDDEE", "#223355");
        AssertNativeSources(Write(target));
        Snapshot(source).Should().Be(before); Snapshot(target).Should().Be(targetBefore);
    }

    [Fact]
    public void FormatPainterFromPaletteAToPaletteBKeepsRawSourcesThroughOneOwnerUndoAndRedo()
    {
        var source = Source(); var sourceBefore = Snapshot(source); var target = Target();
        var paragraph = target.Paragraphs.Single(); var previous = paragraph.Formatting;
        var previousRun = paragraph.Runs.Single().Formatting;

        var owner = Paint(source, target);

        AssertAuthoredSources(paragraph.Formatting);
        AssertAppearance(ParagraphStyleCascade.Resolve(target, paragraph), "#AABBCC", "#CCDDEE", "#223355");
        paragraph.Runs.Single().Formatting.Bold.Should().BeTrue();
        var paintedBefore = Snapshot(target); AssertNativeSources(Write(target)); Snapshot(target).Should().Be(paintedBefore);
        owner.Commands.Undo().Should().BeTrue();
        paragraph.Formatting.Should().Be(previous); paragraph.Runs.Single().Formatting.Should().Be(previousRun);
        owner.Commands.CanUndo.Should().BeFalse("painting run and paragraph formatting is one owner history entry");
        owner.Commands.Redo().Should().BeTrue(); owner.Commands.CanRedo.Should().BeFalse();
        AssertAuthoredSources(paragraph.Formatting);
        AssertAppearance(ParagraphStyleCascade.Resolve(target, paragraph), "#AABBCC", "#CCDDEE", "#223355");
        AssertNativeSources(Write(target));
        Snapshot(target).Should().Be(paintedBefore);
        Snapshot(source).Should().Be(sourceBefore); target.Theme.ColorScheme.Accent1.Should().Be("AABBCC");
    }

    [Fact]
    public void NativeSnapshotOfPaintedFormattingKeepsBothThemeChannelsNilEdgesOpaquePayloadAndSourcePurity()
    {
        var source = Source(); var sourceBefore = Snapshot(source); var target = Target();
        _ = Paint(source, target);
        var targetBefore = Snapshot(target);

        var clone = DocxSnapshotCodec.Clone(target);
        var again = DocxSnapshotCodec.Clone(clone);

        foreach (var snapshot in new[] { clone, again })
        {
            var paragraph = snapshot.Paragraphs.Single();
            snapshot.Should().NotBeSameAs(target); paragraph.Should().NotBeSameAs(target.Paragraphs.Single());
            AssertAuthoredSources(paragraph.Formatting);
            snapshot.Theme.ColorScheme.Accent1.Should().Be("AABBCC");
            AssertAppearance(ParagraphStyleCascade.Resolve(snapshot, paragraph), "#AABBCC", "#CCDDEE", "#223355");
            var before = Snapshot(snapshot); AssertNativeSources(Write(snapshot)); Snapshot(snapshot).Should().Be(before);
        }
        Snapshot(target).Should().Be(targetBefore); Snapshot(source).Should().Be(sourceBefore);
    }

    private static DocumentEditingSession Paint(TextDocument source, TextDocument target)
    {
        // This is the same public probe/capture/owner route used by the native Format Painter command.
        var probe = DocumentFormattingProbePlanner.Resolve(source, source.Paragraphs.Single(), 0);
        var owner = new DocumentEditingSession(); owner.LoadDocument(target);
        owner.Interaction.ToggleFormatPainter(probe.Run, probe.Paragraph).Should().BeTrue();
        owner.Interaction.TryApplyFormatPainter(new DocumentTextRange(new DocumentTextPosition(0, 0),
            new DocumentTextPosition(0, target.Paragraphs.Single().PlainText.Length))).Should().BeTrue();
        return owner;
    }

    private static void AssertAppearance(ParagraphFormatting formatting, string background, string foreground, string border)
    {
        formatting.ShadingColorHex.Should().Be(background);
        formatting.Shading!.Foreground!.ColorHex.Should().Be(foreground);
        formatting.BorderDefinition!.Edges.Bottom!.Color!.ColorHex.Should().Be(border);
        formatting.BorderDefinition.Edges.Top!.StyleToken.Should().Be("nil");
    }

    private static void AssertAuthoredSources(ParagraphFormatting formatting)
    {
        var shading = formatting.Shading!;
        shading.PatternToken.Should().Be("pct20");
        shading.Background!.Theme.Should().Be(new WordThemeColor("accent1", "010203"));
        shading.Foreground!.Theme.Should().Be(new WordThemeColor("accent2", "040506"));
        shading.Background.LiteralToken.Should().BeNull(); shading.Foreground.LiteralToken.Should().BeNull();
        Payload(shading.SourceXml).Should().Be("shading");
        var border = formatting.BorderDefinition!;
        border.Edges.Bottom!.Color!.Theme.Should().Be(new WordThemeColor("accent3", "070809"));
        border.Edges.Bottom.Color.LiteralToken.Should().BeNull();
        border.Edges.Bottom.StyleToken.Should().Be("double"); border.Edges.Bottom.WidthPt.Should().Be(1.25); border.Edges.Bottom.SpacePt.Should().Be(2);
        border.Edges.Top!.StyleToken.Should().Be("nil"); border.Edges.Top.Color.Should().BeNull();
        border.Edges.Left.Should().BeNull(); border.Edges.Right.Should().BeNull();
        border.Edges.Between.Should().BeNull(); border.Edges.Bar.Should().BeNull();
        Payload(border.SourceXml).Should().Be("border"); Payload(border.Edges.Top.SourceXml).Should().Be("off");
        Payload(border.Edges.Bottom.SourceXml).Should().Be("bottom");
    }

    private static void AssertNativeSources(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        using var input = zip.GetEntry("word/document.xml")!.Open();
        var properties = XDocument.Load(input).Descendants(W + "p").Single().Element(W + "pPr")!;
        var shading = properties.Element(W + "shd")!;
        ((string?)shading.Attribute(W + "val")).Should().Be("pct20");
        ((string?)shading.Attribute(W + "fill")).Should().Be("010203");
        ((string?)shading.Attribute(W + "themeFill")).Should().Be("accent1");
        ((string?)shading.Attribute(W + "color")).Should().Be("040506");
        ((string?)shading.Attribute(W + "themeColor")).Should().Be("accent2");
        ((string?)shading.Attribute(Extension + "payload")).Should().Be("shading");
        var border = properties.Element(W + "pBdr")!;
        border.Elements().Select(edge => edge.Name.LocalName).Should().Equal("top", "bottom");
        ((string?)border.Attribute(Extension + "payload")).Should().Be("border");
        var top = border.Element(W + "top")!;
        ((string?)top.Attribute(W + "val")).Should().Be("nil"); top.Attribute(W + "color").Should().BeNull();
        top.Attribute(W + "themeColor").Should().BeNull(); ((string?)top.Attribute(Extension + "payload")).Should().Be("off");
        var bottom = border.Element(W + "bottom")!;
        ((string?)bottom.Attribute(W + "val")).Should().Be("double"); ((string?)bottom.Attribute(W + "sz")).Should().Be("10");
        ((string?)bottom.Attribute(W + "space")).Should().Be("2");
        ((string?)bottom.Attribute(W + "color")).Should().Be("070809"); ((string?)bottom.Attribute(W + "themeColor")).Should().Be("accent3");
        ((string?)bottom.Attribute(Extension + "payload")).Should().Be("bottom");
    }

    private static TextDocument Source()
    {
        var source = new TextDocument
        {
            DefaultParagraph = new ParagraphFormatting
            {
                Shading = new() { PatternToken = "pct20", Background = WordParagraphColor.FromTheme(new("accent1", "010203")),
                    Foreground = WordParagraphColor.FromTheme(new("accent2", "040506")), SourceXml = SourceXml("shd", "shading") },
                BorderDefinition = ParagraphBorder.FromNative(new(
                    Top: ParagraphBorderStroke.Nil with { SourceXml = SourceXml("top", "off") },
                    Bottom: new() { StyleToken = "double", WidthPt = 1.25, SpacePt = 2,
                        Color = WordParagraphColor.FromTheme(new("accent3", "070809")), SourceXml = SourceXml("bottom", "bottom") }), SourceXml("pBdr", "border")),
            },
        };
        source.Theme = Palette(source.Theme, "116699", "224466", "778899");
        var paragraph = new Paragraph("source"); paragraph.Runs.Single().Formatting = new RunFormatting { Bold = true };
        source.Blocks.Add(paragraph); return source;
    }

    private static TextDocument Target()
    {
        var target = new TextDocument(); target.Theme = Palette(target.Theme, "AABBCC", "CCDDEE", "223355");
        var paragraph = new Paragraph("target")
        { Formatting = new ParagraphFormatting { ShadingColorHex = "#550000", BorderDefinition = ParagraphBorder.Cleared } };
        paragraph.Runs.Single().Formatting = new RunFormatting { Italic = true };
        target.Blocks.Add(paragraph); return target;
    }

    private static DocumentTheme Palette(DocumentTheme theme, string accent1, string accent2, string accent3) => theme with
    { ColorScheme = theme.ColorScheme with { Accent1 = accent1, Accent2 = accent2, Accent3 = accent3 } };
    private static string SourceXml(string name, string payload)
    {
        XNamespace mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
        return new XElement(W + name, new XAttribute(XNamespace.Xmlns + "x", Extension),
            new XAttribute(mc + "Ignorable", "x"), new XAttribute(Extension + "payload", payload)).ToString(SaveOptions.DisableFormatting);
    }
    private static string? Payload(string? xml) => xml is null ? null : (string?)XElement.Parse(xml).Attribute(Extension + "payload");
    private static byte[] Write(TextDocument document)
    { using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray(); }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { document.DefaultParagraph, document.Theme, document.Styles, Paragraphs = document.Blocks.OfType<Paragraph>().ToArray() });
}
