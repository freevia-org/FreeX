using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

// Original XML, not DocxWriter-generated input, distinguishes direct off/Baseline from omission.
// ISO element contracts: Microsoft Learn Vanish, DoubleStrike and VerticalTextAlignment classes.
public sealed class ExplicitInheritedFontResetDocxTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string StyleId = "InheritedReset";

    [Theory]
    [InlineData("hidden")]
    [InlineData("double-strike")]
    [InlineData("baseline")]
    public void AuthoredDirectResetOverridesTheInheritedValueWithoutErasingItsStyle(string property)
    {
        var input = Fixture(property); AssertOriginalXml(input, property); AssertValid(input);
        var document = Read(input); AssertReadControls(document, property);
        var paragraph = document.Paragraphs.Should().ContainSingle().Which;
        var run = paragraph.Runs.Single(item => item.Text == "RESET"); var raw = run.Formatting;
        var style = document.Styles[StyleId]; var inherited = style.Run;
        var effective = RunStyleCascade.Resolve(document, paragraph, run);
        AssertReset(effective, property);
        effective.Italic.Should().BeTrue(); effective.Bold.Should().BeTrue(); effective.ColorHex.Should().Be("#112233");
        run.Formatting.Should().BeSameAs(raw); run.StyleId.Should().Be(StyleId);
        document.Styles[StyleId].Should().BeSameAs(style); style.Run.Should().BeSameAs(inherited);
        paragraph.PlainText.Should().Be("ONOMITTEDRESET");
    }

    [Theory]
    [InlineData("hidden")]
    [InlineData("double-strike")]
    [InlineData("baseline")]
    public void PublicSaveRetainsTheDirectResetTokenAndFreshReadKeepsTheTwoDifferentRoles(string property)
    {
        var input = Fixture(property); AssertOriginalXml(input, property); AssertValid(input);
        var document = Read(input); AssertReadControls(document, property);
        var paragraph = document.Paragraphs.Should().ContainSingle().Which; var runs = paragraph.Runs.ToArray();
        var raw = runs.Select(run => run.Formatting).ToArray(); var style = document.Styles[StyleId];
        using var output = new MemoryStream(); DocxWriter.Write(document, output); var saved = output.ToArray();
        // Independent of the reader/cascade assertion above: omission is not an allowed serialization
        // of an originally explicit reset, even when the current model has already lost that intent.
        AssertOriginalXml(saved, property); AssertValid(saved);
        var fresh = Read(saved); AssertReadControls(fresh, property);
        var restored = fresh.Paragraphs.Should().ContainSingle().Which;
        AssertReset(RunStyleCascade.Resolve(fresh, restored, restored.Runs.Single(run => run.Text == "RESET")), property);
        paragraph.Runs.Should().Equal(runs);
        for (var index = 0; index < runs.Length; index++) { paragraph.Runs[index].Should().BeSameAs(runs[index]); runs[index].Formatting.Should().BeSameAs(raw[index]); }
        document.Styles[StyleId].Should().BeSameAs(style); paragraph.PlainText.Should().Be("ONOMITTEDRESET");
    }

    private static void AssertReadControls(TextDocument document, string property)
    {
        var paragraph = document.Paragraphs.Should().ContainSingle().Which;
        paragraph.Runs.Select(run => run.Text).Should().Equal("ON", "OMITTED", "RESET");
        var directOn = paragraph.Runs[0]; var omitted = paragraph.Runs[1]; var reset = paragraph.Runs[2];
        directOn.StyleId.Should().BeNull(); omitted.StyleId.Should().Be(StyleId); reset.StyleId.Should().Be(StyleId);
        AssertEnabled(directOn.Formatting, property); AssertEnabled(document.Styles[StyleId].Run, property);
        AssertReset(omitted.Formatting, property); AssertReset(reset.Formatting, property);
        AssertEnabled(RunStyleCascade.Resolve(document, paragraph, directOn), property);
        AssertEnabled(RunStyleCascade.Resolve(document, paragraph, omitted), property);
        omitted.Formatting.Italic.Should().BeTrue(); reset.Formatting.Italic.Should().BeTrue();
        reset.Formatting.ColorHex.Should().Be("#112233"); reset.Formatting.Bold.Should().BeFalse();
        document.Styles[StyleId].Run.Bold.Should().BeTrue();
        paragraph.PlainText.Should().Be("ONOMITTEDRESET");
    }

    private static void AssertEnabled(RunFormatting formatting, string property)
    {
        if (property == "hidden") formatting.Hidden.Should().BeTrue();
        else if (property == "double-strike") formatting.DoubleStrikethrough.Should().BeTrue();
        else formatting.VerticalAlign.Should().Be(VerticalAlign.Superscript);
    }
    private static void AssertReset(RunFormatting formatting, string property)
    {
        if (property == "hidden") formatting.Hidden.Should().BeFalse();
        else if (property == "double-strike") formatting.DoubleStrikethrough.Should().BeFalse();
        else formatting.VerticalAlign.Should().Be(VerticalAlign.Baseline);
    }
    private static string Element(string property) => property switch
    {
        "hidden" => "vanish", "double-strike" => "dstrike", "baseline" => "vertAlign",
        _ => throw new ArgumentOutOfRangeException(nameof(property)),
    };
    private static XElement On(string property) => new(W + Element(property), new XAttribute(W + "val", property == "baseline" ? "superscript" : "1"));
    private static XElement Off(string property) => new(W + Element(property), new XAttribute(W + "val", property == "baseline" ? "baseline" : "0"));

    private static byte[] Fixture(string property)
    {
        var body = new XDocument(new XElement(W + "document", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
            new XElement(W + "body", new XElement(W + "p",
                new XElement(W + "r", new XElement(W + "rPr", new XElement(W + "i"), On(property)), new XElement(W + "t", "ON")),
                new XElement(W + "r", new XElement(W + "rPr", new XElement(W + "rStyle", new XAttribute(W + "val", StyleId)), new XElement(W + "i")), new XElement(W + "t", "OMITTED")),
                new XElement(W + "r", new XElement(W + "rPr", new XElement(W + "rStyle", new XAttribute(W + "val", StyleId)), new XElement(W + "i"),
                    property == "baseline" ? new XElement(W + "color", new XAttribute(W + "val", "112233")) : Off(property),
                    property == "baseline" ? Off(property) : new XElement(W + "color", new XAttribute(W + "val", "112233"))), new XElement(W + "t", "RESET"))))));
        var styles = new XDocument(new XElement(W + "styles", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
            new XElement(W + "style", new XAttribute(W + "type", "character"), new XAttribute(W + "styleId", StyleId),
                new XElement(W + "name", new XAttribute(W + "val", "Inherited Reset")), new XElement(W + "rPr", new XElement(W + "b"), On(property)))));
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
                  <Override PartName="/word/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml"/>
                </Types>
                """);
            Write(zip, "_rels/.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rDocument" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
                </Relationships>
                """);
            Write(zip, "word/_rels/document.xml.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rStyles" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
                </Relationships>
                """);
            Write(zip, "word/document.xml", body.ToString(SaveOptions.DisableFormatting));
            Write(zip, "word/styles.xml", styles.ToString(SaveOptions.DisableFormatting));
        }
        return output.ToArray();
    }
    private static void AssertOriginalXml(byte[] bytes, string property)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read);
        var body = Xml(zip, "word/document.xml"); var styles = Xml(zip, "word/styles.xml");
        XElement Properties(string text) => body.Descendants(W + "r").Single(run => run.Element(W + "t")?.Value == text).Element(W + "rPr")!;
        var inherited = styles.Descendants(W + "style").Single(style => style.Attribute(W + "styleId")?.Value == StyleId);
        inherited.Attribute(W + "type")!.Value.Should().Be("character");
        inherited.Element(W + "rPr")!.Element(W + Element(property)).Should().NotBeNull();
        Properties("ON").Element(W + Element(property)).Should().NotBeNull();
        Properties("OMITTED").Element(W + Element(property)).Should().BeNull();
        var reset = Properties("RESET"); reset.Element(W + "rStyle")!.Attribute(W + "val")!.Value.Should().Be(StyleId);
        reset.Element(W + Element(property)).Should().NotBeNull("an authored direct reset must not become omission");
        var token = reset.Element(W + Element(property))!.Attribute(W + "val")!.Value;
        if (property == "baseline") token.Should().Be("baseline");
        else (token is "0" or "false" or "off").Should().BeTrue();
        reset.Element(W + "i").Should().NotBeNull(); reset.Element(W + "color")!.Attribute(W + "val")!.Value.Should().Be("112233");
        if (property == "double-strike") reset.Element(W + "strike").Should().BeNull("strike and dstrike may not coexist on this fixture run");
    }
    private static void AssertValid(byte[] bytes)
    {
        using var package = WordprocessingDocument.Open(new MemoryStream(bytes, false), false);
        new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Select(error => error.Description).Should().BeEmpty();
        package.PackageProperties.Creator.Should().BeNullOrEmpty(); package.PackageProperties.LastModifiedBy.Should().BeNullOrEmpty();
    }
    private static void Write(ZipArchive zip, string name, string text)
    { using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new System.Text.UTF8Encoding(false)); writer.Write(text); }
    private static XDocument Xml(ZipArchive zip, string name) { using var stream = zip.GetEntry(name)!.Open(); return XDocument.Load(stream); }
    private static TextDocument Read(byte[] bytes) { using var input = new MemoryStream(bytes, false); return DocxReader.Read(input); }
}
