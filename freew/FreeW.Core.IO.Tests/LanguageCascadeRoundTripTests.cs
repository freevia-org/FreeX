using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Free.Shared.Opc;

namespace FreeW.Core.IO.Tests;

public sealed class LanguageCascadeRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Defaults = "<w:lang w:val=\"en-US\" w:eastAsia=\"ja-JP\" w:bidi=\"ar-SA\"/>";
    private const string Explicit = "<w:lang w:val=\"fr-FR\" w:eastAsia=\"zh-CN\" w:bidi=\"he-IL\"/>";

    [Theory]
    [InlineData("defaults")]
    [InlineData("paragraph")]
    [InlineData("character")]
    [InlineData("direct")]
    [InlineData("default-paragraph")]
    public void AuthoredTriplesAndWholeElementOmissionKeepRawAndEffectiveValuesForTwoCycles(string level)
    {
        // Every overriding w:lang declares all three attributes. Missing entire elements inherit;
        // this deliberately does not specify Word's missing-attribute behavior inside a partial element.
        var styleId = level == "default-paragraph" ? null : "Child";
        var runStyle = level == "character" ? "CharChild" : null;
        var styles = $"<w:styles xmlns:w=\"{W}\"><w:docDefaults><w:rPrDefault><w:rPr>{Defaults}</w:rPr></w:rPrDefault></w:docDefaults>"
            + $"<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"DefaultP\"><w:name w:val=\"Default P\"/><w:rPr>{(level == "default-paragraph" ? Explicit : "")}</w:rPr></w:style>"
            + $"<w:style w:type=\"paragraph\" w:styleId=\"Base\"><w:name w:val=\"Base\"/><w:rPr>{(level == "paragraph" ? Explicit : "")}</w:rPr></w:style>"
            + "<w:style w:type=\"paragraph\" w:styleId=\"Child\"><w:name w:val=\"Child\"/><w:basedOn w:val=\"Base\"/><w:rPr><w:b/></w:rPr></w:style>"
            + $"<w:style w:type=\"character\" w:styleId=\"CharBase\"><w:name w:val=\"Char Base\"/><w:rPr>{(level == "character" ? Explicit : "")}</w:rPr></w:style>"
            + "<w:style w:type=\"character\" w:styleId=\"CharChild\"><w:name w:val=\"Char Child\"/><w:basedOn w:val=\"CharBase\"/><w:rPr><w:i/></w:rPr></w:style></w:styles>";
        var paragraphProperties = styleId is null ? "" : $"<w:pPr><w:pStyle w:val=\"{styleId}\"/></w:pPr>";
        var properties = (runStyle is null ? "" : $"<w:rStyle w:val=\"{runStyle}\"/>") + (level == "direct" ? Explicit : "");
        var bytes = Package($"<w:document xmlns:w=\"{W}\"><w:body><w:p>{paragraphProperties}<w:r><w:rPr>{properties}</w:rPr><w:t>Mixed text</w:t></w:r></w:p></w:body></w:document>", styles);
        for (var cycle = 0; cycle <= 2; cycle++)
        {
            using var input = new MemoryStream(bytes); var document = DocxReader.Read(input);
            var paragraph = document.Blocks.OfType<Paragraph>().Single(); var run = paragraph.Runs.Single();
            paragraph.StyleId.Should().Be(styleId); run.StyleId.Should().Be(runStyle);
            Triple(document.DefaultRun).Should().Be(("en-US", "ja-JP", "ar-SA"));
            Triple(run.Formatting).Should().Be(level == "direct" ? ("fr-FR", "zh-CN", "he-IL") : (null, null, null));
            document.Styles["Child"].BasedOnStyleId.Should().Be("Base"); document.Styles["CharChild"].BasedOnStyleId.Should().Be("CharBase");
            var raw = Part(bytes, "word/document.xml").Descendants(W + "r").Single().Element(W + "rPr")?.Element(W + "lang");
            if (level == "direct") AssertLang(raw!, "fr-FR", "zh-CN", "he-IL"); else raw.Should().BeNull();
            var stylePart = Part(bytes, "word/styles.xml");
            AssertLang(stylePart.Descendants(W + "docDefaults").Single().Descendants(W + "lang").Single(), "en-US", "ja-JP", "ar-SA");
            var authoredStyle = level switch { "paragraph" => "Base", "character" => "CharBase", "default-paragraph" => "DefaultP", _ => null };
            foreach (var style in stylePart.Descendants(W + "style"))
            {
                var lang = style.Element(W + "rPr")?.Element(W + "lang");
                if ((string?)style.Attribute(W + "styleId") == authoredStyle && authoredStyle is not null) AssertLang(lang!, "fr-FR", "zh-CN", "he-IL");
                else lang.Should().BeNull("effective defaults must not become authored style metadata");
            }
            var expected = level == "defaults" ? ("en-US", "ja-JP", "ar-SA") : ("fr-FR", "zh-CN", "he-IL");
            Triple(RunStyleCascade.Resolve(document, paragraph, run)).Should().Be(expected, "cycle {0} must retain the effective three-axis declaration", cycle);
            if (cycle < 2) { using var output = new MemoryStream(); DocxWriter.Write(document, output); bytes = output.ToArray(); }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedWordStylesPreserveInheritedAxesWhenFlattenedAndAfterTwoCycles(bool declaredOnBase)
    {
        var nestedLanguages = declaredOnBase ? ("de-DE", "ko-KR", "fa-IR") : ("fr-FR", "ja-JP", "he-IL");
        var nestedStyles = $"<w:styles xmlns:w=\"{W}\"><w:docDefaults><w:rPrDefault><w:rPr><w:lang w:val=\"fr-FR\" w:eastAsia=\"ja-JP\" w:bidi=\"he-IL\"/></w:rPr></w:rPrDefault></w:docDefaults>"
            + $"<w:style w:type=\"paragraph\" w:styleId=\"ForeignBase\"><w:name w:val=\"Foreign Base\"/><w:rPr>{(declaredOnBase ? "<w:lang w:val=\"de-DE\" w:eastAsia=\"ko-KR\" w:bidi=\"fa-IR\"/>" : "")}</w:rPr></w:style>"
            + "<w:style w:type=\"paragraph\" w:styleId=\"ForeignChild\"><w:name w:val=\"Foreign Child\"/><w:basedOn w:val=\"ForeignBase\"/><w:rPr><w:b/></w:rPr></w:style></w:styles>";
        var nested = Package($"<w:document xmlns:w=\"{W}\"><w:body><w:p><w:pPr><w:pStyle w:val=\"ForeignChild\"/></w:pPr><w:r><w:t>Nested text</w:t></w:r></w:p></w:body></w:document>", nestedStyles);
        var hostStyles = $"<w:styles xmlns:w=\"{W}\"><w:docDefaults><w:rPrDefault><w:rPr>{Defaults}</w:rPr></w:rPrDefault></w:docDefaults></w:styles>";
        var bytes = Package($"<w:document xmlns:w=\"{W}\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><w:body><w:altChunk r:id=\"chunk\"/></w:body></w:document>", hostStyles, nested);
        for (var cycle = 0; cycle <= 2; cycle++)
        {
            using var input = new MemoryStream(bytes); var document = DocxReader.Read(input);
            var paragraph = document.Blocks.OfType<Paragraph>().Single(); paragraph.PlainText.Should().Be("Nested text"); paragraph.StyleId.Should().NotBeNull();
            Triple(document.DefaultRun).Should().Be(("en-US", "ja-JP", "ar-SA"), "nested defaults must not overwrite the host defaults");
            Triple(document.Styles[paragraph.StyleId!].Run).Should().Be(nestedLanguages, "the imported child style must retain the flattened nested language values before rendering");
            Triple(paragraph.Runs.Single().Formatting).Should().Be((null, null, null));
            Triple(RunStyleCascade.Resolve(document, paragraph, paragraph.Runs.Single())).Should().Be(nestedLanguages);
            if (cycle < 2)
            {
                using var output = new MemoryStream(); DocxWriter.Write(document, output); bytes = output.ToArray();
                var importedStyle = Part(bytes, "word/styles.xml").Descendants(W + "style").Single(s => (string?)s.Attribute(W + "styleId") == paragraph.StyleId);
                AssertLang(importedStyle.Element(W + "rPr")!.Element(W + "lang")!, nestedLanguages.Item1, nestedLanguages.Item2, nestedLanguages.Item3);
            }
        }
    }

    private static (string? Latin, string? EastAsia, string? Bidi) Triple(RunFormatting value) => (value.LanguageTag, value.EastAsiaLanguageTag, value.BidiLanguageTag);
    private static void AssertLang(XElement lang, string latin, string eastAsia, string bidi)
    {
        lang.Should().NotBeNull(); lang.Attribute(W + "val")?.Value.Should().Be(latin);
        lang.Attribute(W + "eastAsia")?.Value.Should().Be(eastAsia); lang.Attribute(W + "bidi")?.Value.Should().Be(bidi);
    }
    private static XDocument Part(byte[] bytes, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes)); using var entry = zip.GetEntry(name)!.Open(); return XDocument.Load(entry);
    }
    private static byte[] Package(string document, string styles, byte[]? nested = null)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            void Add(string name, string text) { var entry = zip.CreateEntry(name); using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false)); writer.Write(text); }
            const string type = "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml";
            Add("[Content_Types].xml", $"<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"docx\" ContentType=\"{type}\"/><Override PartName=\"/word/document.xml\" ContentType=\"{type}\"/></Types>");
            Add("_rels/.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"doc\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
            Add("word/document.xml", document); Add("word/styles.xml", styles);
            var relationship = nested is null ? "" : $"<Relationship Id=\"chunk\" Type=\"{Ooxml.AltChunkRelType}\" Target=\"nested.docx\"/>";
            Add("word/_rels/document.xml.rels", $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"styles\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>{relationship}</Relationships>");
            if (nested is not null) { using var stream = zip.CreateEntry("word/nested.docx").Open(); stream.Write(nested); }
        }
        return output.ToArray();
    }
}
