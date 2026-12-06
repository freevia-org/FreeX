using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Free.Shared.Opc;

namespace FreeW.Core.IO.Tests;

public sealed class RunRtlOffRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string OffXml = "<w:rtl w:val=\"0\"/>";
    private static RunFormatting Off => RunFormatting.Default with { ExplicitlyOff = RunToggleOverrides.Rtl };

    [Theory]
    [InlineData("defaults")]
    [InlineData("paragraph")]
    [InlineData("character")]
    [InlineData("direct")]
    [InlineData("default-paragraph")]
    public void AuthoredOffKeepsRawPresenceAndEffectiveDirectionForTwoSaves(string level)
    {
        var styles = Styles(level);
        var pStyle = level == "default-paragraph" ? "" : "<w:pPr><w:pStyle w:val=\"Child\"/></w:pPr>";
        var rPr = level == "direct" ? OffXml : level == "character" ? "<w:rStyle w:val=\"CharChild\"/>" : "";
        var bytes = Package($"<w:document xmlns:w=\"{W}\"><w:body><w:p>{pStyle}<w:r><w:rPr>{rPr}</w:rPr><w:t>123</w:t></w:r></w:p></w:body></w:document>", styles);
        for (var cycle = 0; cycle <= 2; cycle++)
        {
            var document = Read(bytes); var paragraph = document.Blocks.OfType<Paragraph>().Single(); var run = paragraph.Runs.Single();
            var authored = level switch { "defaults" => document.DefaultRun, "paragraph" => document.Styles["Child"].Run,
                "character" => document.Styles["CharChild"].Run, "default-paragraph" => document.Styles["DefaultP"].Run, _ => run.Formatting };
            authored.Rtl.Should().BeFalse(); authored.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Rtl);
            RunStyleCascade.Resolve(document, paragraph, run).Rtl.Should().BeFalse();
            if (level != "direct") run.Formatting.ExplicitlyOff.Should().NotHaveFlag(RunToggleOverrides.Rtl);
            var snapshot = authored;
            var written = Write(document);
            var part = Part(written, level == "direct" ? "word/document.xml" : "word/styles.xml");
            var tokens = level switch
            {
                "defaults" => part.Descendants(W + "docDefaults").Single().Descendants(W + "rtl"),
                "direct" => part.Descendants(W + "r").Single().Descendants(W + "rtl"),
                _ => part.Descendants(W + "style").Single(style => (string?)style.Attribute(W + "styleId") ==
                    (level == "paragraph" ? "Child" : level == "character" ? "CharChild" : "DefaultP")).Descendants(W + "rtl")
            };
            tokens.Should().ContainSingle().Which.Attribute(W + "val")!.Value.Should().Be("0");
            authored.Should().BeSameAs(snapshot); bytes = written;
        }
    }

    [Theory]
    [InlineData("false")]
    [InlineData("off")]
    [InlineData("0")]
    public void FalseLexicalFormsOverrideTrueInheritance(string token)
    {
        var bytes = Package($"<w:document xmlns:w=\"{W}\"><w:body><w:p><w:r><w:rPr><w:rtl w:val=\"{token}\"/></w:rPr><w:t>123</w:t></w:r></w:p></w:body></w:document>", Styles("positive"));
        var document = Read(bytes); var paragraph = document.Blocks.OfType<Paragraph>().Single();
        paragraph.Runs.Single().Formatting.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Rtl);
        RunStyleCascade.Resolve(document, paragraph, paragraph.Runs.Single()).Rtl.Should().BeFalse();
    }

    [Fact]
    public void OmissionInheritsWithoutMaterializingOffAndExplicitOnWins()
    {
        var document = new TextDocument { DefaultRun = new RunFormatting { Rtl = true } }; document.Blocks.Clear();
        var paragraph = new Paragraph("123"); paragraph.Runs.Add(new Run("456", Off with { Rtl = true })); document.Blocks.Add(paragraph);
        var bytes = Write(document); var runs = Part(bytes, "word/document.xml").Descendants(W + "r").ToArray();
        runs[0].Element(W + "rPr")?.Element(W + "rtl").Should().BeNull();
        runs[1].Element(W + "rPr")!.Element(W + "rtl")!.Attribute(W + "val").Should().BeNull();
        var reopened = Read(bytes); var actual = reopened.Blocks.OfType<Paragraph>().Single();
        actual.Runs.Should().OnlyContain(run => RunStyleCascade.Resolve(reopened, actual, run).Rtl);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedDefaultsAndStyleOffSurviveFlatteningIntoTrueHost(bool offInDefaults)
    {
        var nestedStyle = offInDefaults
            ? $"<w:styles xmlns:w=\"{W}\"><w:docDefaults><w:rPrDefault><w:rPr>{OffXml}</w:rPr></w:rPrDefault></w:docDefaults><w:style w:type=\"paragraph\" w:styleId=\"Child\"><w:name w:val=\"Child\"/><w:rPr><w:b/></w:rPr></w:style></w:styles>"
            : Styles("paragraph");
        var nested = Package($"<w:document xmlns:w=\"{W}\"><w:body><w:p><w:pPr><w:pStyle w:val=\"Child\"/></w:pPr><w:r><w:t>123</w:t></w:r></w:p></w:body></w:document>", nestedStyle);
        // Host style names must not collide: this fixture isolates RTL flattening rather than the
        // reader's separate, deliberate source-name reuse policy for imported Word styles.
        var bytes = Package($"<w:document xmlns:w=\"{W}\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><w:body><w:altChunk r:id=\"chunk\"/></w:body></w:document>", $"<w:styles xmlns:w=\"{W}\"><w:docDefaults><w:rPrDefault><w:rPr><w:rtl/></w:rPr></w:rPrDefault></w:docDefaults></w:styles>", nested);
        for (var cycle = 0; cycle <= 2; cycle++)
        {
            var document = Read(bytes); document.DefaultRun.Rtl.Should().BeTrue();
            var paragraph = document.Blocks.OfType<Paragraph>().Single(); paragraph.PlainText.Should().Be("123");
            var imported = document.Styles[paragraph.StyleId!].Run;
            imported.Rtl.Should().BeFalse(); imported.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Rtl);
            RunStyleCascade.Resolve(document, paragraph, paragraph.Runs.Single()).Rtl.Should().BeFalse();
            bytes = Write(document);
        }
    }

    [Fact]
    public void RtfLtrAndRtlTransitionsRetainOffVersusOmissionAcrossTwoSaves()
    {
        using var input = new MemoryStream(Encoding.ASCII.GetBytes(@"{\rtf1\ansi {\ltrch 12\rtlch 34}{56}}"));
        var document = RtfReader.Read(input);
        for (var cycle = 0; cycle <= 2; cycle++)
        {
            var runs = document.Blocks.OfType<Paragraph>().Single().Runs;
            var off = runs.Single(run => run.Text == "12"); var on = runs.Single(run => run.Text == "34"); var omitted = runs.Single(run => run.Text == "56");
            off.Formatting.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Rtl); off.Formatting.Rtl.Should().BeFalse();
            on.Formatting.Rtl.Should().BeTrue(); on.Formatting.ExplicitlyOff.Should().NotHaveFlag(RunToggleOverrides.Rtl);
            omitted.Formatting.Rtl.Should().BeFalse(); omitted.Formatting.ExplicitlyOff.Should().NotHaveFlag(RunToggleOverrides.Rtl);
            document.DefaultRun = new RunFormatting { Rtl = true };
            var paragraph = document.Blocks.OfType<Paragraph>().Single();
            RunStyleCascade.Resolve(document, paragraph, off).Rtl.Should().BeFalse();
            using var output = new MemoryStream(); RtfWriter.Write(document, output);
            Encoding.ASCII.GetString(output.ToArray()).Should().Contain(@"\ltrch");
            output.Position = 0; document = RtfReader.Read(output);
        }
    }

    private static string Styles(string level) => $"<w:styles xmlns:w=\"{W}\"><w:docDefaults><w:rPrDefault><w:rPr>{(level == "defaults" ? OffXml : "<w:rtl/>")}</w:rPr></w:rPrDefault></w:docDefaults>"
        + $"<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"DefaultP\"><w:name w:val=\"Default P\"/><w:rPr>{(level == "default-paragraph" ? OffXml : "")}</w:rPr></w:style>"
        + $"<w:style w:type=\"paragraph\" w:styleId=\"Child\"><w:name w:val=\"Child\"/><w:rPr>{(level == "paragraph" ? OffXml : "")}</w:rPr></w:style>"
        + $"<w:style w:type=\"character\" w:styleId=\"CharChild\"><w:name w:val=\"Character\"/><w:rPr>{(level == "character" ? OffXml : "")}</w:rPr></w:style></w:styles>";
    private static TextDocument Read(byte[] bytes) { using var stream = new MemoryStream(bytes); return DocxReader.Read(stream); }
    private static byte[] Write(TextDocument document) { using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray(); }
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
