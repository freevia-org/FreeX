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

    private static void Equivalent(XElement actual, XElement expected) =>
        XNode.DeepEquals(actual, expected).Should().BeTrue("the native theme keeps every unedited slot, attribute and opaque node");

    private static XElement Scheme(XDocument document) => document.Root!.Element(A + "themeElements")!.Element(A + "clrScheme")!;

    private static XDocument Theme(string heading = "Cambria", string body = "Calibri") => new(
        new XElement(A + "theme", new XAttribute("name", "Foreign theme"), new XAttribute(E + "root", "keep"),
            new XElement(A + "themeElements",
                new XElement(A + "clrScheme", new XAttribute("name", "Foreign palette"), new XAttribute(E + "palette", "keep"),
                    Names.Select((name, index) => new XElement(A + name, new XAttribute(E + "slot", name),
                        index == 0
                            ? new XElement(A + "sysClr", new XAttribute("val", "windowText"), new XAttribute("lastClr", Colors[index]))
                            : new XElement(A + "srgbClr", new XAttribute("val", Colors[index]), new XAttribute(E + "color", "keep"))))),
                new XElement(A + "fontScheme", new XAttribute("name", "Foreign fonts"),
                    new XElement(A + "majorFont", new XElement(A + "latin", new XAttribute("typeface", heading)),
                        new XElement(A + "ea", new XAttribute("typeface", "Native major"))),
                    new XElement(A + "minorFont", new XElement(A + "latin", new XAttribute("typeface", body)),
                        new XElement(A + "font", new XAttribute("script", "Arab"), new XAttribute("typeface", "Native minor")))),
                new XElement(A + "fmtScheme", new XAttribute("name", "Foreign effects"),
                    new XElement(A + "fillStyleLst"), new XElement(A + "lnStyleLst"),
                    new XElement(A + "effectStyleLst"), new XElement(A + "bgFillStyleLst"), new XElement(E + "format", "keep"))),
            new XElement(A + "objectDefaults", new XAttribute(E + "object", "keep")),
            new XElement(A + "extLst", new XElement(A + "ext", new XAttribute("uri", "urn:freew:test:extension"), new XElement(E + "value", "keep")))));

    private static byte[] Native(XDocument theme)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Put("[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>");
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
