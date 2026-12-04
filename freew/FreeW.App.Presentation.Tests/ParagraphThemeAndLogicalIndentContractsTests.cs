using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;

namespace FreeW.App.Presentation.Tests;

/// <summary>
/// Positive contracts expressible through current public APIs. A value-equal replacement of a default
/// color cannot yet express "choose literal instead of theme"; that separate intent API is not invented here.
/// Shared coordinator calls are portable UI-command evidence, not synthesized native input events.
/// </summary>
public sealed class ParagraphThemeAndLogicalIndentContractsTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Extension = "urn:freew:test:paragraph-origins";
    private const string Fallback = "#010203";

    [Theory]
    [InlineData("shading", "accent1", "#116699")]
    [InlineData("border", "accent1", "#116699")]
    [InlineData("shading", "accent5", "#556677")]
    [InlineData("border", "accent5", "#556677")]
    public void EffectiveDefaultColorUsesTheActualThemeSlotRatherThanItsDifferentCachedLiteral(string kind, string slot, string expected)
    {
        var source = Native(slot: slot); var before = Snapshot(source);
        var effective = ParagraphStyleCascade.Resolve(source, Body(source));
        (kind == "shading" ? effective.ShadingColorHex : effective.Border!.ColorHex).Should().Be(expected);
        Snapshot(source).Should().Be(before);
    }

    [Fact]
    public void AllTwelveImportedPaletteSlotsSurviveSaveAndIndependentDerivedDocumentThemeEdits()
    {
        var source = Native(); var before = Snapshot(source);
        Palette(source.Theme.ColorScheme).Should().Equal(PaletteValues);
        var bytes = Write(source); Snapshot(source).Should().Be(before);
        var scheme = Xml(bytes, "word/theme/theme1.xml").Descendants(A + "clrScheme").Single();
        scheme.Elements().Select(element => (string?)element.Element(A + "srgbClr")?.Attribute("val")).Should().Equal(PaletteValues);
        var derived = MailMerge.MergeRecord(source, new Dictionary<string, string>());
        Palette(derived.Theme.ColorScheme).Should().Equal(PaletteValues);
        derived.Theme = derived.Theme with { PrimaryColorHex = "#AABBCC" };
        derived.Theme.ColorScheme.Accent1.Should().Be("AABBCC");
        Palette(source.Theme.ColorScheme).Should().Equal(PaletteValues); Snapshot(source).Should().Be(before);
    }

    [Theory]
    [InlineData("shading")]
    [InlineData("border")]
    public void DifferentLiteralDefaultEditReplacesItsThemeReferenceAndKeepsUnrelatedOpaqueMetadata(string kind)
    {
        var source = Native();
        source.DefaultParagraph = kind == "shading"
            ? source.DefaultParagraph with { ShadingColorHex = "#AABBCC" }
            : source.DefaultParagraph with { Border = source.DefaultParagraph.Border! with { ColorHex = "#AABBCC" } };
        var before = Snapshot(source); var bytes = Write(source);
        var root = Defaults(bytes); var color = kind == "shading" ? root.Element(W + "shd")! : root.Element(W + "pBdr")!.Element(W + "bottom")!;
        ((string?)color.Attribute(W + (kind == "shading" ? "fill" : "color"))).Should().Be("AABBCC");
        color.Attribute(W + (kind == "shading" ? "themeFill" : "themeColor")).Should().BeNull();
        ((string?)color.Attribute(Extension + "hint")).Should().Be(kind);
        ((string?)root.Element(W + "kinsoku")?.Attribute(W + "val")).Should().Be("0");
        var read = Read(bytes); var effective = ParagraphStyleCascade.Resolve(read, Body(read));
        (kind == "shading" ? effective.ShadingColorHex : effective.Border!.ColorHex).Should().Be("#AABBCC");
        Snapshot(source).Should().Be(before);
    }

    [Theory]
    [InlineData(false, 18, 36)]
    [InlineData(true, 36, 18)]
    public void LogicalDefaultStartAndEndProjectOntoPhysicalSidesUsingEffectiveParagraphDirection(bool rtl, double left, double right)
    {
        var source = Native(rtl); var before = Snapshot(source);
        var effective = ParagraphStyleCascade.Resolve(source, Body(source));
        effective.Rtl.Should().Be(rtl); effective.IndentLeftPt.Should().Be(left); effective.IndentRightPt.Should().Be(right);
        var bytes = Write(source); var ind = Defaults(bytes).Element(W + "ind")!;
        ((string?)ind.Attribute(W + "start")).Should().Be("360"); ((string?)ind.Attribute(W + "end")).Should().Be("720");
        ((string?)ind.Attribute(Extension + "hint")).Should().Be("indent"); Snapshot(source).Should().Be(before);
    }

    [Theory]
    [InlineData(false, "left")]
    [InlineData(false, "right")]
    [InlineData(true, "left")]
    [InlineData(true, "right")]
    public void PhysicalDefaultSideEditChangesTheDirectionMappedLogicalAxisAndRetainsTheOtherSide(bool rtl, string side)
    {
        var source = Native(rtl);
        source.DefaultParagraph = side == "left"
            ? source.DefaultParagraph with { IndentLeftPt = 42, IndentLeftIsSet = true }
            : source.DefaultParagraph with { IndentRightPt = 42, IndentRightIsSet = true };
        var before = Snapshot(source); var bytes = Write(source); var ind = Defaults(bytes).Element(W + "ind")!;
        var changed = (side == "left") != rtl ? "start" : "end";
        ((string?)ind.Attribute(W + changed)).Should().Be("840");
        ((string?)ind.Attribute(W + (changed == "start" ? "end" : "start"))).Should().Be(changed == "start" ? "720" : "360");
        ((string?)ind.Attribute(W + "firstLine")).Should().Be("120");
        ((string?)ind.Attribute(Extension + "hint")).Should().Be("indent");
        var read = Read(bytes); var effective = ParagraphStyleCascade.Resolve(read, Body(read));
        effective.IndentLeftPt.Should().Be(side == "left" ? 42 : rtl ? 36 : 18);
        effective.IndentRightPt.Should().Be(side == "right" ? 42 : rtl ? 18 : 36);
        Snapshot(source).Should().Be(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedPhysicalParagraphDialogAuthorsLogicalOverridesInTheCapturedDirectionWithOneHistory(bool rtl)
    {
        var source = Native(rtl); var paragraph = Body(source); var raw = Runs(paragraph);
        var defaults = DefaultSnapshot(source); var before = paragraph.Formatting;
        var session = new DocumentEditingSession(); session.LoadDocument(source);
        var target = ParagraphFormattingTarget.ForBody(source, 0, paragraph);
        session.Paragraphs.ApplyDialogFormattingTargets([target], TextAlignment.Left, 42, rtl ? 18 : 36,
            6, 0, 0, LineSpacingRule.Multiple, 1.15).Should().BeTrue();
        var after = paragraph.Formatting; var bytes = Write(source);
        var ind = Xml(bytes, "word/document.xml").Descendants(W + "ind").Single();
        ((string?)ind.Attribute(W + (rtl ? "end" : "start"))).Should().Be("840");
        var read = Read(bytes); var effective = ParagraphStyleCascade.Resolve(read, Body(read));
        effective.IndentLeftPt.Should().Be(42); effective.IndentRightPt.Should().Be(rtl ? 18 : 36);
        DefaultSnapshot(source).Should().Be(defaults); Runs(paragraph).Should().Be(raw);
        session.Commands.Undo().Should().BeTrue(); paragraph.Formatting.Should().Be(before); session.Commands.CanUndo.Should().BeFalse();
        session.Commands.Redo().Should().BeTrue(); paragraph.Formatting.Should().Be(after); session.Commands.CanRedo.Should().BeFalse();
        DefaultSnapshot(source).Should().Be(defaults); Runs(paragraph).Should().Be(raw);
    }

    [Theory]
    [InlineData("shading", false)]
    [InlineData("shading", true)]
    [InlineData("border", false)]
    [InlineData("border", true)]
    public void SharedBodyLiteralColorOverrideIsExplicitEvenWhenItEqualsTheInheritedCachedFallback(string kind, bool sameFallback)
    {
        var source = Native(); var paragraph = Body(source); var raw = Runs(paragraph);
        var defaults = DefaultSnapshot(source); var before = paragraph.Formatting;
        var session = new DocumentEditingSession(); session.LoadDocument(source);
        var target = ParagraphFormattingTarget.ForBody(source, 0, paragraph); var literal = sameFallback ? Fallback : "#AABBCC";
        if (kind == "shading") session.Paragraphs.SetShadingTargets([target], literal).Should().BeTrue();
        else session.Paragraphs.SetBorderTargets([target], new ParagraphBorder(literal, 1, BottomOnly: true)).Should().BeTrue();
        var after = paragraph.Formatting; var bytes = Write(source);
        var pPr = Xml(bytes, "word/document.xml").Descendants(W + "pPr").Single();
        var color = kind == "shading" ? pPr.Element(W + "shd")! : pPr.Element(W + "pBdr")!.Element(W + "bottom")!;
        ((string?)color.Attribute(W + (kind == "shading" ? "fill" : "color"))).Should().Be(literal.TrimStart('#'));
        color.Attribute(W + (kind == "shading" ? "themeFill" : "themeColor")).Should().BeNull();
        var read = Read(bytes); var effective = ParagraphStyleCascade.Resolve(read, Body(read));
        (kind == "shading" ? effective.ShadingColorHex : effective.Border!.ColorHex).Should().Be(literal);
        var root = Defaults(bytes); var originalColor = kind == "shading" ? root.Element(W + "shd")! : root.Element(W + "pBdr")!.Element(W + "bottom")!;
        ((string?)originalColor.Attribute(W + (kind == "shading" ? "themeFill" : "themeColor"))).Should().Be("accent1");
        ((string?)originalColor.Attribute(Extension + "hint")).Should().Be(kind);
        DefaultSnapshot(source).Should().Be(defaults); Runs(paragraph).Should().Be(raw);
        session.Commands.Undo().Should().BeTrue(); paragraph.Formatting.Should().Be(before); session.Commands.CanUndo.Should().BeFalse();
        session.Commands.Redo().Should().BeTrue(); paragraph.Formatting.Should().Be(after); session.Commands.CanRedo.Should().BeFalse();
        DefaultSnapshot(source).Should().Be(defaults); Runs(paragraph).Should().Be(raw);
    }

    private static readonly string[] PaletteNames = ["dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];
    private static readonly string[] PaletteValues = ["102030", "F0F1F2", "203040", "E0E1E2", "116699", "227744", "883355", "AA6633", "556677", "668899", "1234AB", "7654AB"];
    private static string[] Palette(ThemeColorScheme scheme) =>
        [scheme.Dark1, scheme.Light1, scheme.Dark2, scheme.Light2, scheme.Accent1, scheme.Accent2, scheme.Accent3, scheme.Accent4, scheme.Accent5, scheme.Accent6, scheme.Hyperlink, scheme.FollowedHyperlink];
    private static TextDocument Native(bool rtl = false, string slot = "accent1")
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Put(zip, "word/styles.xml", $"""
                <w:styles xmlns:w="{W}" xmlns:x="{Extension}" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006">
                  <w:docDefaults mc:Ignorable="x"><w:pPrDefault><w:pPr>
                    <w:pBdr><w:bottom w:val="single" w:sz="8" w:color="010203" w:themeColor="{slot}" x:hint="border"/></w:pBdr>
                    <w:shd w:val="clear" w:fill="010203" w:themeFill="{slot}" x:hint="shading"/>
                    <w:kinsoku w:val="0"/>{(rtl ? "<w:bidi/>" : string.Empty)}
                    <w:ind w:start="360" w:end="720" w:firstLine="120" x:hint="indent"/>
                  </w:pPr></w:pPrDefault></w:docDefaults>
                </w:styles>
                """);
            Put(zip, "word/document.xml", $"""
                <w:document xmlns:w="{W}"><w:body><w:p><w:r><w:rPr><w:i/></w:rPr><w:t>literal</w:t></w:r>
                  <w:fldSimple w:instr=" PAGE "><w:r><w:t>cached-source</w:t></w:r></w:fldSimple>
                </w:p></w:body></w:document>
                """);
            Put(zip, "word/_rels/document.xml.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme" Target="theme/theme1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>
                """);
            var colors = PaletteNames.Zip(PaletteValues, (name, value) => new XElement(A + name, new XElement(A + "srgbClr", new XAttribute("val", value))));
            var theme = new XElement(A + "theme", new XAttribute("name", "Contract palette"),
                new XElement(A + "themeElements", new XElement(A + "clrScheme", new XAttribute("name", "Contract colors"), colors),
                    new XElement(A + "fontScheme", new XAttribute("name", "Contract fonts"),
                        FontCollection("majorFont"), FontCollection("minorFont")),
                    new XElement(A + "fmtScheme", new XAttribute("name", "Contract effects"),
                        new XElement(A + "fillStyleLst", Enumerable.Range(0, 3).Select(_ => SolidFill())),
                        new XElement(A + "lnStyleLst", Enumerable.Range(0, 3).Select(_ => new XElement(A + "ln", new XAttribute("w", 9525), SolidFill(), new XElement(A + "prstDash", new XAttribute("val", "solid"))))),
                        new XElement(A + "effectStyleLst", Enumerable.Range(0, 3).Select(_ => new XElement(A + "effectStyle", new XElement(A + "effectLst")))),
                        new XElement(A + "bgFillStyleLst", Enumerable.Range(0, 3).Select(_ => SolidFill())))));
            Put(zip, "word/theme/theme1.xml", theme.ToString(SaveOptions.DisableFormatting));
            Put(zip, "[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/><Override PartName="/word/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml"/><Override PartName="/word/theme/theme1.xml" ContentType="application/vnd.openxmlformats-officedocument.theme+xml"/></Types>
                """);
            Put(zip, "_rels/.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>
                """);
        }
        return Read(output.ToArray());

        static XElement FontCollection(string name) => new(A + name,
            new XElement(A + "latin", new XAttribute("typeface", "Calibri")),
            new XElement(A + "ea", new XAttribute("typeface", string.Empty)),
            new XElement(A + "cs", new XAttribute("typeface", string.Empty)));
        static XElement SolidFill() => new(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", "116699")));
    }
    private static Paragraph Body(TextDocument document) => document.Blocks.OfType<Paragraph>().Single();
    private static XElement Defaults(byte[] bytes) => Xml(bytes, "word/styles.xml").Root!.Element(W + "docDefaults")!.Element(W + "pPrDefault")!.Element(W + "pPr")!;
    private static byte[] Write(TextDocument document) { using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray(); }
    private static TextDocument Read(byte[] bytes) { using var stream = new MemoryStream(bytes); return DocxReader.Read(stream); }
    private static XDocument Xml(byte[] bytes, string name)
    { using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read); using var stream = zip.GetEntry(name)!.Open(); return XDocument.Load(stream); }
    private static void Put(ZipArchive zip, string name, string xml)
    { using var stream = zip.CreateEntry(name).Open(); using var writer = new StreamWriter(stream, new UTF8Encoding(false)); writer.Write(xml); }
    private static string Runs(Paragraph paragraph) => JsonSerializer.Serialize(new { paragraph.Runs, paragraph.MarkFormatting });
    private static string DefaultSnapshot(TextDocument document) => JsonSerializer.Serialize(new
        { document.DefaultParagraph, Original = document.Preserved.DocumentDefaults?.Original?.ToString(SaveOptions.DisableFormatting) });
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
        { document.Theme, document.DefaultParagraph, Paragraphs = document.Blocks.OfType<Paragraph>().ToArray(), Original = document.Preserved.DocumentDefaults?.Original?.ToString(SaveOptions.DisableFormatting) });
}
