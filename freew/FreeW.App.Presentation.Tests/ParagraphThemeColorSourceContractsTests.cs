using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;

namespace FreeW.App.Presentation.Tests;

/// <summary>Native colour-source contracts through current public import/cascade/edit/save APIs.</summary>
public sealed class ParagraphThemeColorSourceContractsTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace E = "urn:freew:test:paragraph-colour";
    private static readonly string[] Slots = ["dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];
    private static readonly string[] Values = ["102030", "F0F1F2", "203040", "E0E1E2", "116699", "227744", "883355", "AA6633", "556677", "668899", "1234AB", "7654AB"];

    [Theory]
    [InlineData("dark1", "#102030")]
    [InlineData("light1", "#F0F1F2")]
    [InlineData("dark2", "#203040")]
    [InlineData("light2", "#E0E1E2")]
    [InlineData("accent1", "#116699")]
    [InlineData("accent2", "#227744")]
    [InlineData("accent3", "#883355")]
    [InlineData("accent4", "#AA6633")]
    [InlineData("accent5", "#556677")]
    [InlineData("accent6", "#668899")]
    [InlineData("hyperlink", "#1234AB")]
    [InlineData("followedHyperlink", "#7654AB")]
    public void AllTwelveParagraphThemeSlotsResolveInsteadOfTheirDifferentCachedFallback(string token, string expected)
    {
        var document = Native("default", ColorProperties(token)); var before = Snapshot(document);
        var effective = ParagraphStyleCascade.Resolve(document, Body(document));
        effective.ShadingColorHex.Should().Be(expected); effective.Border!.ColorHex.Should().Be(expected);
        Snapshot(document).Should().Be(before);
    }

    [Theory]
    [InlineData("default")]
    [InlineData("style")]
    [InlineData("direct")]
    public void DefaultBasedOnStyleAndDirectOriginsResolveWithoutPublishingComputedColours(string origin)
    {
        var document = Native(origin, ColorProperties("accent1")); var before = Snapshot(document);
        var effective = ParagraphStyleCascade.Resolve(document, Body(document));
        effective.ShadingColorHex.Should().Be("#116699"); effective.Border!.ColorHex.Should().Be("#116699");
        var written = Write(document);
        AssertSourceColours(Properties(written, origin), "accent1", "010203");
        Snapshot(document).Should().Be(before);
    }

    [Theory]
    [InlineData("C0504D", null, "BF", "#943634")]
    [InlineData("4F81BD", "99", null, "#95B3D7")]
    [InlineData("4F81BD", "99", "BF", "#95B3D7")]
    public void WordLuminanceTransformsUsePublishedHslExamplesAndTintWinsOverShade(string rgb, string? tint, string? shade, string expected)
    {
        var properties = ColorProperties("accent1");
        properties.Element(W + "shd")!.SetAttributeValue(W + "themeFillTint", tint);
        properties.Element(W + "shd")!.SetAttributeValue(W + "themeFillShade", shade);
        var edge = properties.Element(W + "pBdr")!.Element(W + "bottom")!;
        edge.SetAttributeValue(W + "themeTint", tint); edge.SetAttributeValue(W + "themeShade", shade);
        var document = Native("direct", properties, rgb); var before = Snapshot(document);
        var effective = ParagraphStyleCascade.Resolve(document, Body(document));
        effective.ShadingColorHex.Should().Be(expected); effective.Border!.ColorHex.Should().Be(expected);
        var output = Properties(Write(document), "direct");
        ((string?)output.Element(W + "shd")!.Attribute(W + "themeFillTint")).Should().Be(tint);
        ((string?)output.Element(W + "shd")!.Attribute(W + "themeFillShade")).Should().Be(shade);
        ((string?)output.Element(W + "pBdr")!.Element(W + "bottom")!.Attribute(W + "themeTint")).Should().Be(tint);
        ((string?)output.Element(W + "pBdr")!.Element(W + "bottom")!.Attribute(W + "themeShade")).Should().Be(shade);
        Snapshot(document).Should().Be(before);
    }

    [Theory]
    [InlineData("unknown-slot", null)]
    [InlineData("accent1", "GG")]
    public void UnknownReferenceOrInvalidActiveTransformUsesCachedFallbackAndRetainsRawSource(string token, string? tint)
    {
        var properties = ColorProperties(token); properties.Element(W + "shd")!.SetAttributeValue(W + "themeFillTint", tint);
        properties.Element(W + "pBdr")!.Element(W + "bottom")!.SetAttributeValue(W + "themeTint", tint);
        var document = Native("default", properties); var before = Snapshot(document);
        var effective = ParagraphStyleCascade.Resolve(document, Body(document));
        effective.ShadingColorHex.Should().Be("#010203"); effective.Border!.ColorHex.Should().Be("#010203");
        var output = Properties(Write(document), "default"); AssertSourceColours(output, token, "010203");
        ((string?)output.Element(W + "shd")!.Attribute(W + "themeFillTint")).Should().Be(tint);
        Snapshot(document).Should().Be(before);
    }

    [Theory]
    [InlineData("default")]
    [InlineData("style")]
    [InlineData("direct")]
    public void PatternForegroundBackgroundAutoFallbacksAndOpaqueAttributesSurviveTwoSaves(string origin)
    {
        var properties = ColorProperties("accent1"); var shade = properties.Element(W + "shd")!;
        shade.SetAttributeValue(W + "val", "pct20"); shade.SetAttributeValue(W + "fill", "auto");
        shade.SetAttributeValue(W + "color", "auto"); shade.SetAttributeValue(W + "themeColor", "accent2");
        shade.SetAttributeValue(W + "themeTint", "99"); shade.SetAttributeValue(W + "themeShade", "BF");
        var document = Native(origin, properties); var before = Snapshot(document);
        ParagraphStyleCascade.Resolve(document, Body(document)).ShadingColorHex.Should().Be("#116699");
        var first = Write(document); AssertAttributes(Properties(first, origin).Element(W + "shd")!, shade);
        var second = Write(Read(first)); AssertAttributes(Properties(second, origin).Element(W + "shd")!, shade);
        Snapshot(document).Should().Be(before);
    }

    [Theory]
    [InlineData("default")]
    [InlineData("style")]
    [InlineData("direct")]
    public void HeterogeneousNamedEdgesRetainTheirOwnStyleWidthSpaceThemeAndOffTokens(string origin)
    {
        var properties = new XElement(W + "pPr", AsymmetricBorders());
        var document = Native(origin, properties); var before = Snapshot(document);
        var first = Write(document); AssertBorders(Properties(first, origin).Element(W + "pBdr")!, properties.Element(W + "pBdr")!);
        var second = Write(Read(first)); AssertBorders(Properties(second, origin).Element(W + "pBdr")!, properties.Element(W + "pBdr")!);
        Snapshot(document).Should().Be(before);
    }

    [Theory]
    [InlineData("shading", false)]
    [InlineData("shading", true)]
    [InlineData("border", false)]
    [InlineData("border", true)]
    public void ExplicitLiteralEditClearsADirectThemeLinkEvenWhenItEqualsItsCacheWithOneOwnerHistory(string kind, bool sameCache)
    {
        var document = Native("direct", ColorProperties("accent1")); var paragraph = Body(document);
        var original = paragraph.Formatting; var runs = Runs(paragraph); var resources = Resources(document);
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        var target = ParagraphFormattingTarget.ForBody(document, 0, paragraph); var literal = sameCache ? "#010203" : "#AABBCC";
        if (kind == "shading") session.Paragraphs.SetShadingTargets([target], literal).Should().BeTrue();
        else session.Paragraphs.SetBorderTargets([target], paragraph.Formatting.Border! with { ColorHex = literal }).Should().BeTrue();
        var edited = paragraph.Formatting; var output = Properties(Write(document), "direct");
        var color = kind == "shading" ? output.Element(W + "shd")! : output.Element(W + "pBdr")!.Element(W + "bottom")!;
        ((string?)color.Attribute(W + (kind == "shading" ? "fill" : "color"))).Should().Be(literal.TrimStart('#'));
        color.Attribute(W + (kind == "shading" ? "themeFill" : "themeColor")).Should().BeNull();
        ((string?)color.Attribute(E + "hint")).Should().Be(kind);
        var read = Read(Write(document)); var effective = ParagraphStyleCascade.Resolve(read, Body(read));
        (kind == "shading" ? effective.ShadingColorHex : effective.Border!.ColorHex).Should().Be(literal);
        Runs(paragraph).Should().Be(runs); Resources(document).Should().Be(resources);
        session.Commands.Undo().Should().BeTrue(); paragraph.Formatting.Should().Be(original); session.Commands.CanUndo.Should().BeFalse();
        session.Commands.Redo().Should().BeTrue(); paragraph.Formatting.Should().Be(edited); session.Commands.CanRedo.Should().BeFalse();
        Runs(paragraph).Should().Be(runs); Resources(document).Should().Be(resources);
    }

    [Fact]
    public void FormatPainterFromAnEffectiveCopyRetainsAuthoredColourLinksWhenSaved()
    {
        var document = Native("default", ColorProperties("accent1")); var paragraph = Body(document); var before = Snapshot(document);
        var effective = ParagraphStyleCascade.Resolve(document, paragraph); effective.ShadingColorHex.Should().Be("#116699");
        var painter = FormatPainterClipboard.Capture(paragraph.Runs[0].Formatting, effective);
        var copy = new Paragraph("copy") { Formatting = painter.ApplyTo(ParagraphFormatting.Default) };
        document.Blocks.Add(copy);
        var output = Xml(Write(document), "word/document.xml").Root!.Element(W + "body")!.Elements(W + "p").Last().Element(W + "pPr")!;
        AssertSourceColours(output, "accent1", "010203");
        Snapshot(document).Should().Be(before);
    }

    [Fact]
    public void NativePartialEdgeDefinitionsInheritIndividuallyAndNilCancelsOnlyItsOwnEdge()
    {
        var defaults = new XElement(W + "pPr", new XElement(W + "pBdr", Edge("top", "single", 8, "accent1"), Edge("left", "double", 16, "accent2")));
        var style = new XElement(W + "pPr", new XElement(W + "pBdr", new XElement(W + "top", new XAttribute(W + "val", "nil")), Edge("bottom", "dotted", 24, "accent3")));
        var direct = new XElement(W + "pPr", new XElement(W + "pBdr", Edge("right", "single", 32, "accent4")));
        var document = Native("direct", direct, defaultProperties: defaults, styleProperties: style);
        var before = Snapshot(document); var border = ParagraphStyleCascade.Resolve(document, Body(document)).Border!;
        border.Top.Should().BeFalse(); border.Left.Should().BeTrue(); border.Bottom.Should().BeTrue(); border.Right.Should().BeTrue();
        var written = Write(document);
        AssertBorders(Properties(written, "default").Element(W + "pBdr")!, defaults.Element(W + "pBdr")!);
        AssertBorders(Properties(written, "style").Element(W + "pBdr")!, style.Element(W + "pBdr")!);
        AssertBorders(Properties(written, "direct").Element(W + "pBdr")!, direct.Element(W + "pBdr")!);
        Snapshot(document).Should().Be(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitBottomOnlyAuthoringCancelsOtherInheritedEdgesForConstructorAndPortableCommand(bool command)
    {
        var box = new XElement(W + "pPr", new XElement(W + "pBdr", new[] { "top", "left", "bottom", "right" }.Select(name => Edge(name, "single", 8, "accent1"))));
        var document = Native("default", box); var paragraph = Body(document); var runs = Runs(paragraph);
        var authored = new ParagraphBorder("#AABBCC", 1, BottomOnly: true);
        if (command)
        {
            var session = new DocumentEditingSession(); session.LoadDocument(document);
            session.Paragraphs.SetBorderTargets([ParagraphFormattingTarget.ForBody(document, 0, paragraph)], authored).Should().BeTrue();
        }
        else paragraph.Formatting = paragraph.Formatting with { Border = authored };
        var output = Properties(Write(document), "direct").Element(W + "pBdr")!;
        foreach (var name in new[] { "top", "left", "right" })
            new[] { "nil", "none" }.Should().Contain((string?)output.Element(W + name)?.Attribute(W + "val"));
        var read = Read(Write(document)); ParagraphStyleCascade.Resolve(read, Body(read)).Border!.BottomOnly.Should().BeTrue();
        Runs(paragraph).Should().Be(runs);
    }

    [Fact]
    public void LiteralWithoutThemeStillResolvesThroughTheNativeFixtureWithoutMutatingSource()
    {
        var properties = ColorProperties("accent1"); properties.Element(W + "shd")!.Attribute(W + "themeFill")!.Remove();
        properties.Element(W + "pBdr")!.Element(W + "bottom")!.Attribute(W + "themeColor")!.Remove();
        var document = Native("direct", properties); var before = Snapshot(document);
        var effective = ParagraphStyleCascade.Resolve(document, Body(document));
        effective.ShadingColorHex.Should().Be("#010203"); effective.Border!.ColorHex.Should().Be("#010203");
        Snapshot(document).Should().Be(before);
    }

    [Fact]
    public void BackgroundLiteralEditKeepsTheIndependentPatternForegroundThemeAndOpaqueAttributes()
    {
        var properties = ColorProperties("accent1"); var shade = properties.Element(W + "shd")!;
        shade.SetAttributeValue(W + "val", "pct20"); shade.SetAttributeValue(W + "themeColor", "accent2");
        shade.SetAttributeValue(W + "color", "040506"); shade.SetAttributeValue(W + "themeTint", "99");
        var document = Native("direct", properties); var paragraph = Body(document); var raw = Runs(paragraph);
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        session.Paragraphs.SetShadingTargets([ParagraphFormattingTarget.ForBody(document, 0, paragraph)], "#AABBCC", ShadingPattern.Pct25).Should().BeTrue();
        var output = Properties(Write(document), "direct").Element(W + "shd")!;
        ((string?)output.Attribute(W + "val")).Should().Be("pct25");
        ((string?)output.Attribute(W + "fill")).Should().Be("AABBCC"); output.Attribute(W + "themeFill").Should().BeNull();
        ((string?)output.Attribute(W + "themeColor")).Should().Be("accent2");
        ((string?)output.Attribute(W + "color")).Should().Be("040506");
        ((string?)output.Attribute(W + "themeTint")).Should().Be("99");
        ((string?)output.Attribute(E + "hint")).Should().Be("shading");
        Runs(paragraph).Should().Be(raw);
        session.Commands.Undo().Should().BeTrue(); session.Commands.CanUndo.Should().BeFalse();
        session.Commands.Redo().Should().BeTrue(); session.Commands.CanRedo.Should().BeFalse(); Runs(paragraph).Should().Be(raw);
    }

    [Fact]
    public void NativeNilShadingCancelsInheritedThemeWithoutBecomingMissingOrSolidAuto()
    {
        var direct = new XElement(W + "pPr", new XElement(W + "shd", new XAttribute(W + "val", "nil"), new XAttribute(E + "hint", "off")));
        var document = Native("direct", direct, defaultProperties: ColorProperties("accent1")); var before = Snapshot(document);
        ParagraphStyleCascade.Resolve(document, Body(document)).ShadingColorHex.Should().BeNull();
        var output = Properties(Write(document), "direct").Element(W + "shd")!;
        ((string?)output.Attribute(W + "val")).Should().Be("nil"); ((string?)output.Attribute(E + "hint")).Should().Be("off");
        Snapshot(document).Should().Be(before);
    }

    private static XElement ColorProperties(string token) => new(W + "pPr",
        new XElement(W + "pBdr", Edge("bottom", "single", 8, token)),
        new XElement(W + "shd", new XAttribute(W + "val", "clear"), new XAttribute(W + "color", "auto"),
            new XAttribute(W + "fill", "010203"), new XAttribute(W + "themeFill", token), new XAttribute(E + "hint", "shading")));
    private static XElement Edge(string name, string style, int size, string token) => new(W + name,
        new XAttribute(W + "val", style), new XAttribute(W + "sz", size), new XAttribute(W + "space", size / 8),
        new XAttribute(W + "color", "010203"), new XAttribute(W + "themeColor", token), new XAttribute(E + "hint", "border"));
    private static XElement AsymmetricBorders() => new(W + "pBdr",
        Edge("top", "single", 8, "accent1"), Edge("left", "double", 16, "accent2"), Edge("bottom", "dotted", 24, "accent3"),
        new XElement(W + "right", new XAttribute(W + "val", "single"), new XAttribute(W + "sz", 32), new XAttribute(W + "color", "auto"), new XAttribute(W + "themeColor", "accent4")),
        new XElement(W + "between", new XAttribute(W + "val", "nil"), new XAttribute(W + "color", "auto")),
        new XElement(W + "bar", new XAttribute(W + "val", "none"), new XAttribute(W + "shadow", "0"), new XAttribute(W + "frame", "1")));

    private static TextDocument Native(string origin, XElement properties, string? accent1 = null, XElement? defaultProperties = null, XElement? styleProperties = null)
    {
        var parts = new Dictionary<string, byte[]>();
        using (var zip = new ZipArchive(new MemoryStream(Write(TextDocument.CreateEmpty())), ZipArchiveMode.Read))
            foreach (var entry in zip.Entries) { using var input = entry.Open(); using var output = new MemoryStream(); input.CopyTo(output); parts[entry.FullName] = output.ToArray(); }
        var styles = Parse(parts["word/styles.xml"]); AddFixtureCompatibility(styles.Root!);
        var defaults = styles.Root!.Element(W + "docDefaults");
        if (defaults is null) styles.Root!.AddFirst(defaults = new XElement(W + "docDefaults"));
        var paragraphDefaults = new XElement(W + "pPrDefault", new XElement(defaultProperties ?? (origin == "default" ? properties : new XElement(W + "pPr"))));
        if (defaults.Element(W + "pPrDefault") is { } existingDefaults) existingDefaults.ReplaceWith(paragraphDefaults);
        else defaults.Add(paragraphDefaults);
        styles.Root!.Add(new XElement(W + "style", new XAttribute(W + "type", "paragraph"), new XAttribute(W + "styleId", "ColourBase"),
            new XElement(W + "name", new XAttribute(W + "val", "Colour base")), new XElement(styleProperties ?? (origin == "style" ? properties : new XElement(W + "pPr")))));
        styles.Root!.Add(new XElement(W + "style", new XAttribute(W + "type", "paragraph"), new XAttribute(W + "styleId", "ColourDerived"),
            new XElement(W + "name", new XAttribute(W + "val", "Colour derived")), new XElement(W + "basedOn", new XAttribute(W + "val", "ColourBase"))));
        parts["word/styles.xml"] = Serialize(styles);
        var direct = new XElement(origin == "direct" ? properties : new XElement(W + "pPr"));
        direct.AddFirst(new XElement(W + "pStyle", new XAttribute(W + "val", "ColourDerived")));
        direct.Add(new XElement(W + "rPr", new XElement(W + "b"), new XElement(W + "color", new XAttribute(W + "val", "070809"), new XAttribute(W + "themeColor", "accent6"))));
        var body = Parse(parts["word/document.xml"]); AddFixtureCompatibility(body.Root!); body.Root!.Element(W + "body")!.ReplaceNodes(new XElement(W + "p", direct,
            new XElement(W + "r", new XElement(W + "rPr", new XElement(W + "i"), new XElement(W + "color", new XAttribute(W + "val", "040506"), new XAttribute(W + "themeColor", "accent4"), new XAttribute(W + "themeTint", "99"))), new XElement(W + "t", "before")),
            new XElement(W + "fldSimple", new XAttribute(W + "instr", "PAGE"), new XElement(W + "r", new XElement(W + "t", "cached-source"))),
            new XElement(W + "r", new XElement(W + "t", "after"))));
        parts["word/document.xml"] = Serialize(body);
        var theme = Parse(parts["word/theme/theme1.xml"]); var scheme = theme.Root!.Element(A + "themeElements")!.Element(A + "clrScheme")!;
        for (var index = 0; index < Slots.Length; index++) scheme.Element(A + Slots[index])!.ReplaceNodes(new XElement(A + "srgbClr", new XAttribute("val", index == 4 && accent1 is not null ? accent1 : Values[index])));
        parts["word/theme/theme1.xml"] = Serialize(theme);
        using var result = new MemoryStream();
        using (var zip = new ZipArchive(result, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var part in parts) { using var output = zip.CreateEntry(part.Key).Open(); output.Write(part.Value); }
        return Read(result.ToArray());
    }
    private static void AddFixtureCompatibility(XElement root)
    {
        XNamespace mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
        root.SetAttributeValue(XNamespace.Xmlns + "colourFixture", E.NamespaceName);
        root.SetAttributeValue(XNamespace.Xmlns + "mc", mc.NamespaceName);
        var tokens = ((string?)root.Attribute(mc + "Ignorable") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        root.SetAttributeValue(mc + "Ignorable", string.Join(" ", tokens.Append("colourFixture").Distinct()));
    }

    private static void AssertSourceColours(XElement properties, string token, string cached)
    {
        var shading = properties.Element(W + "shd")!; var border = properties.Element(W + "pBdr")!.Element(W + "bottom")!;
        ((string?)shading.Attribute(W + "fill")).Should().Be(cached); ((string?)shading.Attribute(W + "themeFill")).Should().Be(token);
        ((string?)border.Attribute(W + "color")).Should().Be(cached); ((string?)border.Attribute(W + "themeColor")).Should().Be(token);
        ((string?)shading.Attribute(E + "hint")).Should().Be("shading"); ((string?)border.Attribute(E + "hint")).Should().Be("border");
    }
    private static void AssertBorders(XElement actual, XElement expected)
    {
        actual.Elements().Select(edge => edge.Name).Should().Equal(expected.Elements().Select(edge => edge.Name));
        foreach (var edge in expected.Elements()) AssertAttributes(actual.Element(edge.Name)!, edge);
    }
    private static void AssertAttributes(XElement actual, XElement expected)
    {
        actual.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration).ToDictionary(attribute => attribute.Name, attribute => attribute.Value)
            .Should().BeEquivalentTo(expected.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration).ToDictionary(attribute => attribute.Name, attribute => attribute.Value));
    }
    private static XElement Properties(byte[] bytes, string origin)
    {
        if (origin == "direct") return Xml(bytes, "word/document.xml").Root!.Element(W + "body")!.Element(W + "p")!.Element(W + "pPr")!;
        var styles = Xml(bytes, "word/styles.xml");
        return origin == "default" ? styles.Root!.Element(W + "docDefaults")!.Element(W + "pPrDefault")!.Element(W + "pPr")!
            : styles.Root!.Elements(W + "style").Single(style => (string?)style.Attribute(W + "styleId") == "ColourBase").Element(W + "pPr")!;
    }
    private static Paragraph Body(TextDocument document) => (Paragraph)document.Blocks[0];
    private static string Runs(Paragraph paragraph) => JsonSerializer.Serialize(new { paragraph.Runs, paragraph.MarkFormatting });
    private static string Resources(TextDocument document) => JsonSerializer.Serialize(new { document.DefaultParagraph, Styles = document.Styles.ToDictionary(pair => pair.Key, pair => pair.Value.Paragraph) });
    private static string Snapshot(TextDocument document) => Resources(document) + Runs(Body(document)) + JsonSerializer.Serialize(Body(document).Formatting);
    private static byte[] Write(TextDocument document) { using var output = new MemoryStream(); DocxWriter.Write(document, output); return output.ToArray(); }
    private static TextDocument Read(byte[] bytes) { using var input = new MemoryStream(bytes); return DocxReader.Read(input); }
    private static XDocument Xml(byte[] bytes, string name) { using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read); using var input = zip.GetEntry(name)!.Open(); return XDocument.Load(input); }
    private static XDocument Parse(byte[] bytes) { using var input = new MemoryStream(bytes); return XDocument.Load(input); }
    private static byte[] Serialize(XDocument document) { using var output = new MemoryStream(); document.Save(output, SaveOptions.DisableFormatting); return output.ToArray(); }
}
