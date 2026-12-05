using System.IO;
using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class HiddenStyleRoundTripTests
{
    private static readonly XNamespace W = Ooxml.W;

    [Theory]
    [InlineData("absent", false)]
    [InlineData(null, true)]
    [InlineData("1", true)]
    [InlineData("0", false)]
    [InlineData("false", false)]
    [InlineData("off", false)]
    public void NativeHiddenValuesSurviveSemanticallyWithoutChangingFormattingOrReferences(string? token, bool hidden)
    {
        var source = new TextDocument();
        source.Styles["parent"] = new DocumentStyle
        {
            Id = "parent", Name = "Native paragraph format",
            Paragraph = new ParagraphFormatting { IndentLeftPt = 18, IndentLeftIsSet = true },
            Run = new RunFormatting { Bold = true, FontFamily = "Calibri", FontSizePt = 14 },
        };
        source.Styles["visible"] = new DocumentStyle
        { Id = "visible", Name = "Visible child", BasedOnStyleId = "parent", NextStyleId = "parent" };
        source.Blocks.Add(new Paragraph("native hidden content") { StyleId = "visible" });
        using var stream = new MemoryStream(); stream.Write(Write(source)); stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var styles = Xml(zip, "word/styles.xml");
            if (token != "absent") styles.Root!.Elements(W + "style").Single(s => (string?)s.Attribute(W + "styleId") == "parent")
                .Element(W + "name")!.AddAfterSelf(new XElement(W + "hidden", token is null ? null : new XAttribute(W + "val", token)));
            ReplaceXml(zip, "word/styles.xml", styles);
        }

        var imported = Read(stream.ToArray());
        var reopened = Read(Write(imported));

        foreach (var document in new[] { imported, reopened })
        {
            document.Styles["parent"].HiddenFromUi.Should().Be(hidden);
            document.Styles["visible"].HiddenFromUi.Should().BeFalse();
            document.Styles["visible"].BasedOnStyleId.Should().Be("parent");
            document.Styles["visible"].NextStyleId.Should().Be("parent");
            var paragraph = document.Paragraphs.Single();
            paragraph.StyleId.Should().Be("visible");
            ParagraphStyleCascade.Resolve(document, paragraph).IndentLeftPt.Should().Be(18);
            var run = RunStyleCascade.Resolve(document, paragraph, paragraph.Runs.Single());
            run.Bold.Should().BeTrue(); run.FontFamily.Should().Be("Calibri"); run.FontSizePt.Should().Be(14);
        }
        source.Styles["parent"].HiddenFromUi.Should().BeFalse();
        source.Styles["visible"].BasedOnStyleId.Should().Be("parent");
    }

    [Fact]
    public void GeneratedAltChunkContextsAreHiddenAcrossReopenWhileAuthoredNamesRemainOrdinaryStyles()
    {
        var nested = new TextDocument
        {
            DefaultRun = new RunFormatting { FontFamily = "Calibri", FontSizePt = 14 },
            DefaultParagraph = new ParagraphFormatting { IndentRightPt = 36, IndentRightIsSet = true },
        };
        nested.Styles["base"] = new DocumentStyle
        { Id = "base", Name = "Source base", Paragraph = new ParagraphFormatting { IndentLeftPt = 18, IndentLeftIsSet = true } };
        nested.Styles["leaf"] = new DocumentStyle
        { Id = "leaf", Name = "Source leaf", BasedOnStyleId = "base", Run = new RunFormatting { Italic = true } };
        nested.Styles["authoredHidden"] = new DocumentStyle
        { Id = "authoredHidden", Name = "Authored hidden", HiddenFromUi = true };
        nested.Blocks.Add(new Paragraph("IMPORTED_STYLED") { StyleId = "leaf" });
        nested.Blocks.Add(new Paragraph("IMPORTED_DEFAULT"));
        nested.Blocks.Add(new Paragraph("IMPORTED_HIDDEN") { StyleId = "authoredHidden" });
        var host = new TextDocument();
        const string ordinaryId = "AltChunk1_ParagraphContext1";
        host.Styles[ordinaryId] = new DocumentStyle { Id = ordinaryId, Name = "Imported paragraph context" };
        host.Blocks.Add(new Paragraph("HOST") { StyleId = ordinaryId });

        var imported = Materialize(host, nested);
        var reopened = Read(Write(imported));

        foreach (var document in new[] { imported, reopened })
        {
            document.Styles[ordinaryId].HiddenFromUi.Should().BeFalse("an authored ID/name is not a visibility discriminator");
            document.Styles["leaf"].HiddenFromUi.Should().BeFalse();
            document.Styles["authoredHidden"].HiddenFromUi.Should().BeTrue();
            var styled = document.Paragraphs.Single(p => p.PlainText == "IMPORTED_STYLED");
            var parentId = document.Styles[styled.StyleId!].BasedOnStyleId;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (parentId is not null)
            {
                seen.Add(parentId).Should().BeTrue("the paragraph context graph must be acyclic");
                var context = document.Styles[parentId];
                context.HiddenFromUi.Should().BeTrue(); context.QuickFormat.Should().BeFalse(); context.IsDefault.Should().BeFalse();
                context.Run.Should().Be(RunFormatting.Default);
                parentId = context.BasedOnStyleId;
            }
            seen.Should().HaveCount(2, "the raw base paragraph and defaults remain separate layers");
            var plain = document.Paragraphs.Single(p => p.PlainText == "IMPORTED_DEFAULT");
            document.Styles[plain.StyleId!].HiddenFromUi.Should().BeTrue();
            var effective = ParagraphStyleCascade.Resolve(document, styled);
            effective.IndentLeftPt.Should().Be(18); effective.IndentRightPt.Should().Be(36);
            var run = RunStyleCascade.Resolve(document, styled, styled.Runs.Single());
            run.Italic.Should().BeTrue(); run.FontFamily.Should().Be("Calibri"); run.FontSizePt.Should().Be(14);
        }
        nested.Styles["leaf"].BasedOnStyleId.Should().Be("base");
        nested.Styles["base"].HiddenFromUi.Should().BeFalse();
        host.Styles[ordinaryId].HiddenFromUi.Should().BeFalse();
    }

    private static byte[] Write(TextDocument document)
    { using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray(); }
    private static TextDocument Read(byte[] bytes)
    { using var stream = new MemoryStream(bytes); return DocxReader.Read(stream); }
    private static XDocument Xml(ZipArchive zip, string name)
    { using var input = zip.GetEntry(name)!.Open(); return XDocument.Load(input); }
    private static void ReplaceXml(ZipArchive zip, string name, XDocument xml)
    { zip.GetEntry(name)!.Delete(); using var output = zip.CreateEntry(name).Open(); xml.Save(output); }
    private static TextDocument Materialize(TextDocument host, TextDocument nested)
    {
        using var stream = new MemoryStream(); stream.Write(Write(host)); stream.Position = 0;
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var document = Xml(zip, "word/document.xml"); var body = document.Root!.Element(W + "body")!;
            var chunk = new XElement(W + "altChunk", new XAttribute(r + "id", "rIdHiddenChunk"));
            if (body.Element(W + "sectPr") is { } section) section.AddBeforeSelf(chunk); else body.Add(chunk);
            ReplaceXml(zip, "word/document.xml", document);
            var relationships = Xml(zip, "word/_rels/document.xml.rels");
            relationships.Root!.Add(new XElement(rel + "Relationship", new XAttribute("Id", "rIdHiddenChunk"),
                new XAttribute("Type", Ooxml.AltChunkRelType), new XAttribute("Target", "hidden.docx")));
            ReplaceXml(zip, "word/_rels/document.xml.rels", relationships);
            var types = Xml(zip, "[Content_Types].xml");
            types.Root!.Add(new XElement(ct + "Override", new XAttribute("PartName", "/word/hidden.docx"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml")));
            ReplaceXml(zip, "[Content_Types].xml", types);
            using var payload = zip.CreateEntry("word/hidden.docx").Open(); payload.Write(Write(nested));
        }
        return Read(stream.ToArray());
    }
}
