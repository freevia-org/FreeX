using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class DocxThemePalettePreservationTests
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace E = "urn:freew:test:theme-preservation";
    private static readonly string[] Names = ["dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];
    private static readonly string[] Colors = ["102030", "F0F1F2", "203040", "E0E1E2", "116699", "227744", "883355", "AA6633", "556677", "668899", "1234AB", "7654AB"];

    [Fact]
    public void NativeSystemColorFallbackAndOpaqueThemeSurviveTwoUnchangedSaves()
    {
        var source = Theme(); var document = Read(Native(source));
        document.Theme.ColorScheme.Dark1.Should().Be("102030");
        document.Theme.ColorScheme.Accent5.Should().Be("556677");
        var first = ThemePart(Write(document));
        Equivalent(first.Root!, source.Root!);
        var second = ThemePart(Write(Read(Write(document))));
        Equivalent(second.Root!, source.Root!);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void LegacyAccentEditPreservesTheOtherElevenSlotsAndTheirRawColorKinds(int slot)
    {
        var source = Theme(); var document = Read(Native(source));
        var original = document.Theme;
        document.Theme = slot switch
        {
            1 => original with { PrimaryColorHex = "#AABBCC" },
            2 => original with { HeadingColorHex = "#AABBCC" },
            _ => original with { HeadingAccentColorHex = "#AABBCC" },
        };
        var actual = ThemePart(Write(document));
        var expected = new XDocument(source);
        var color = Scheme(expected).Element(A + $"accent{slot}")!.Element(A + "srgbClr")!;
        color.SetAttributeValue("val", "AABBCC");
        Equivalent(actual.Root!, expected.Root!);
        var read = Read(Write(document));
        read.Theme.ColorScheme.Dark1.Should().Be("102030");
        read.Theme.ColorScheme.Accent5.Should().Be("556677");
        original.PrimaryColorHex.Should().Be("#116699");
    }

    [Fact]
    public void ApplyingColorsCopiesTheFullSourcePaletteAndItsSystemColorRepresentation()
    {
        var source = Read(Native(Theme()));
        var target = Read(Native(Theme("Target heading", "Target body")));
        var originalFonts = (target.Theme.HeadingFont, target.Theme.BodyFont);
        DocumentTheme.ApplyColors(target, source.Theme);
        var actual = ThemePart(Write(target));
        Equivalent(Scheme(actual), Scheme(Theme()));
        (target.Theme.HeadingFont, target.Theme.BodyFont).Should().Be(originalFonts);
        var fonts = actual.Root!.Element(A + "themeElements")!.Element(A + "fontScheme")!;
        fonts.Element(A + "majorFont")!.Element(A + "latin")!.Attribute("typeface")!.Value.Should().Be("Target heading");
        target.Theme.ColorScheme.Should().Be(source.Theme.ColorScheme);
    }

    [Fact]
    public void FontEditChangesOnlyItsLatinTypefaceAndKeepsNonLatinAndOpaqueData()
    {
        var source = Theme(); var document = Read(Native(source));
        document.Theme = document.Theme with { HeadingFont = "Georgia" };
        var expected = new XDocument(source);
        expected.Root!.Element(A + "themeElements")!.Element(A + "fontScheme")!
            .Element(A + "majorFont")!.Element(A + "latin")!.SetAttributeValue("typeface", "Georgia");
        Equivalent(ThemePart(Write(document)).Root!, expected.Root!);
    }

    [Fact]
    public void ApplyingEqualRgbLiteralPaletteStillReplacesTheSourceSystemColorKind()
    {
        var systemXml = Theme(); var literalXml = new XDocument(systemXml);
        Scheme(literalXml).Element(A + "dk1")!.Element(A + "sysClr")!.ReplaceWith(
            new XElement(A + "srgbClr", new XAttribute("val", "102030")));
        var target = Read(Native(systemXml)); var source = Read(Native(literalXml));
        target.Theme.ColorScheme.Dark1.Should().Be(source.Theme.ColorScheme.Dark1);
        DocumentTheme.ApplyColors(target, source.Theme);
        var actual = ThemePart(Write(target));
        Scheme(actual).Element(A + "dk1")!.Element(A + "sysClr").Should().BeNull();
        Equivalent(Scheme(actual), Scheme(literalXml));
        Equivalent(ThemePart(Write(source)).Root!, literalXml.Root!);
        // An unchanged independently reloaded system source remains system-based.
        Equivalent(ThemePart(Write(Read(Native(systemXml)))).Root!, systemXml.Root!);
    }

    [Fact]
    public void ExplicitOfficeEffectsReplaceForeignEffectsInsteadOfMistakingThemForTheFallback()
    {
        var source = Theme(); var document = Read(Native(source));
        document.Theme.EffectSetName.Should().Be("Foreign effects");
        DocumentEffectSet.Apply(document, DocumentEffectSet.Default);
        var actual = ThemePart(Write(document));
        var format = actual.Root!.Element(A + "themeElements")!.Element(A + "fmtScheme")!;
        format.Attribute("name")!.Value.Should().Be("Office");
        format.Element(A + "lnStyleLst")!.Elements(A + "ln").Select(line => (int)line.Attribute("w")!).Should().Equal(6350, 12700, 19050);
        format.Element(A + "extLst")!.Descendants(E + "format").Single().Value.Should().Be("keep");
        Equivalent(Scheme(actual), Scheme(source));
        Equivalent(actual.Root.Element(A + "extLst")!, source.Root!.Element(A + "extLst")!);
        Read(Write(document)).Theme.EffectSetName.Should().Be("Office");
    }

    [Fact]
    public void SameRgbLegacyAccentSetterDoesNotInventLiteralSourceIntent()
    {
        var source = Theme();
        Scheme(source).Element(A + "accent1")!.Element(A + "srgbClr")!.ReplaceWith(
            new XElement(A + "sysClr", new XAttribute("val", "windowText"), new XAttribute("lastClr", "116699")));
        var document = Read(Native(source));
        document.Theme = document.Theme with { PrimaryColorHex = "#116699" };
        Equivalent(ThemePart(Write(document)).Root!, source.Root!);
    }

    [Fact]
    public void UnchangedNativeColorTransformsRemainOnTheirOriginalSourceKind()
    {
        var source = Theme();
        Scheme(source).Element(A + "accent5")!.Element(A + "srgbClr")!.Add(new XElement(A + "shade", new XAttribute("val", "50000")));
        var document = Read(Native(source));
        // This is a raw interchange assertion, not a new independent DrawingML colour-math oracle.
        Equivalent(ThemePart(Write(document)).Root!, source.Root!);
    }

    [Fact]
    public void ApplyingForeignPaletteToPlainThemeCarriesItsInheritedMarkupCompatibilityScope()
    {
        var source = Read(Native(Theme())); var target = TextDocument.CreateEmpty();
        DocumentTheme.ApplyColors(target, source.Theme);
        var actual = ThemePart(Write(target)); var palette = Scheme(actual);
        palette.Element(A + "dk1")!.Element(A + "sysClr")!.Attribute("lastClr")!.Value.Should().Be("102030");
        palette.Attribute(E + "palette")!.Value.Should().Be("keep");
        palette.GetNamespaceOfPrefix("e").Should().Be(E);
        var compatibility = XName.Get("Ignorable", "http://schemas.openxmlformats.org/markup-compatibility/2006");
        palette.AncestorsAndSelf().Select(element => (string?)element.Attribute(compatibility))
            .Where(value => value != null).SelectMany(value => value!.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Should().Contain("e");
        actual.Root!.Attribute(E + "root").Should().BeNull("applying colours does not replace the target's theme root");
        Read(Write(target)).Theme.ColorScheme.Should().Be(source.Theme.ColorScheme);
        target.Theme.HeadingFont.Should().Be(DocumentTheme.Default.HeadingFont);
    }

    private static void Equivalent(XElement actual, XElement expected)
    {
        // A moved palette may materialize inherited namespace/MC declarations on its own root.
        // Compare that subtree in standalone scope; full-theme assertions still compare the exact tree.
        if (actual.Name == A + "clrScheme")
        {
            actual = Standalone(actual);
            expected = Standalone(expected);
        }
        XNode.DeepEquals(actual, expected).Should().BeTrue("the native theme keeps every unedited slot, attribute and opaque node");
        static XElement Standalone(XElement source)
        {
            var copy = new XElement(source);
            XNamespace compatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";
            foreach (var attribute in source.AncestorsAndSelf().Reverse().SelectMany(element => element.Attributes())
                .Where(attribute => attribute.IsNamespaceDeclaration || attribute.Name.Namespace == compatibility
                    || attribute.Name.Namespace == XNamespace.Xml))
                copy.SetAttributeValue(attribute.Name, attribute.Value);
            return copy;
        }
    }

    private static XElement Scheme(XDocument document) => document.Root!.Element(A + "themeElements")!.Element(A + "clrScheme")!;

    private static XDocument Theme(string heading = "Cambria", string body = "Calibri")
    {
        var theme = new XDocument(
        new XElement(A + "theme", new XAttribute("name", "Foreign theme"),
            new XAttribute(XNamespace.Xmlns + "e", E.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "mc", "http://schemas.openxmlformats.org/markup-compatibility/2006"),
            new XAttribute(XName.Get("Ignorable", "http://schemas.openxmlformats.org/markup-compatibility/2006"), "e"),
            new XAttribute(E + "root", "keep"),
            new XElement(A + "themeElements",
                new XElement(A + "clrScheme", new XAttribute("name", "Foreign palette"), new XAttribute(E + "palette", "keep"),
                    Names.Select((name, index) => new XElement(A + name, new XAttribute(E + "slot", name),
                        index == 0
                            ? new XElement(A + "sysClr", new XAttribute("val", "windowText"), new XAttribute("lastClr", Colors[index]))
                            : new XElement(A + "srgbClr", new XAttribute("val", Colors[index]), new XAttribute(E + "color", "keep"))))),
                new XElement(A + "fontScheme", new XAttribute("name", "Foreign fonts"),
                    new XElement(A + "majorFont", new XElement(A + "latin", new XAttribute("typeface", heading)),
                        new XElement(A + "ea", new XAttribute("typeface", "Native major")), new XElement(A + "cs", new XAttribute("typeface", "Native complex"))),
                    new XElement(A + "minorFont", new XElement(A + "latin", new XAttribute("typeface", body)),
                        new XElement(A + "ea", new XAttribute("typeface", "Native minor")), new XElement(A + "cs", new XAttribute("typeface", "Native complex")),
                        new XElement(A + "font", new XAttribute("script", "Arab"), new XAttribute("typeface", "Native minor")))),
                new XElement(A + "fmtScheme", new XAttribute("name", "Foreign effects"),
                    new XElement(A + "fillStyleLst", Enumerable.Range(0, 3).Select(_ => new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "phClr"))))),
                    new XElement(A + "lnStyleLst", Enumerable.Range(1, 3).Select(index => new XElement(A + "ln", new XAttribute("w", index * 25400),
                        new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "phClr"))), new XElement(A + "prstDash", new XAttribute("val", "solid"))))),
                    new XElement(A + "effectStyleLst", Enumerable.Range(0, 3).Select(_ => new XElement(A + "effectStyle", new XElement(A + "effectLst")))),
                    new XElement(A + "bgFillStyleLst", Enumerable.Range(0, 3).Select(_ => new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "phClr"))))),
                    new XElement(A + "extLst", new XElement(A + "ext", new XAttribute("uri", "urn:freew:test:format"), new XElement(E + "format", "keep"))))),
            new XElement(A + "objectDefaults", new XAttribute(E + "object", "keep")),
            new XElement(A + "extLst", new XElement(A + "ext", new XAttribute("uri", "urn:freew:test:extension"), new XElement(E + "value", "keep")))));

        return XDocument.Parse(theme.ToString(SaveOptions.DisableFormatting));
    }

    private static byte[] Native(XDocument theme)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Put("[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/><Override PartName=\"/word/theme/custom.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.theme+xml\"/></Types>");
            Put("_rels/.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
            Put("word/document.xml", "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>Body</w:t></w:r></w:p></w:body></w:document>");
            Put("word/_rels/document.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"theme\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme\" Target=\"theme/custom.xml\"/></Relationships>");
            Put("word/theme/custom.xml", theme.ToString(SaveOptions.DisableFormatting));
            void Put(string name, string text)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
        }
        return output.ToArray();
    }

    private static TextDocument Read(byte[] bytes) { using var stream = new MemoryStream(bytes); return DocxReader.Read(stream); }
    private static byte[] Write(TextDocument document) { using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray(); }
    private static XDocument ThemePart(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        using var entry = zip.GetEntry("word/theme/theme1.xml")!.Open();
        return XDocument.Load(entry);
    }
}
