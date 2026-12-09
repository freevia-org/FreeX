using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class SimplePageFieldEmptyCacheTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/package/2006/content-types";

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void AuthoredEmptyPageTextIsDifferentFromAnAbsentResult(bool explicitEmptyText, bool locked)
    {
        Run.PageNumberField().Text.Should().Be("1", "the existing insertion factory remains independently initialized");
        var bytes = NativePackage(explicitEmptyText, locked); var originalBytes = bytes.ToArray();
        using (var package = WordprocessingDocument.Open(new MemoryStream(bytes, false), false))
            new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Select(error => error.Description).Should().BeEmpty();
        using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        {
            var xml = ReadXml(zip, "word/document.xml");
            var field = xml.Descendants(W + "fldSimple").Should().ContainSingle().Which;
            field.Attribute(W + "instr")!.Value.Should().Be(" PAGE ");
            var run = field.Elements(W + "r").Should().ContainSingle().Which;
            run.Elements(W + "t").Should().HaveCount(explicitEmptyText ? 1 : 0);
            if (explicitEmptyText) run.Element(W + "t")!.Value.Should().BeEmpty();
        }
        using var input = new MemoryStream(bytes); var document = DocxReader.Read(input);
        bytes.Should().Equal(originalBytes);
        var paragraph = document.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which;
        paragraph.Runs.Should().HaveCount(3); var runs = paragraph.Runs.ToArray(); var page = runs[1];
        runs[0].Text.Should().Be("LEFT"); runs[2].Text.Should().Be("RIGHT");
        page.FieldKind.Should().Be(RunFieldKind.PageNumber); page.FieldLocked.Should().Be(locked);
        page.ComplexField.Should().BeNull(); page.Formatting.Italic.Should().BeTrue();
        var expectedCache = explicitEmptyText ? "" : "1";
        page.Text.Should().Be(expectedCache, "an authored empty w:t is source data; only absent result text uses compatibility fallback");
        paragraph.PlainText.Should().Be("LEFT" + expectedCache + "RIGHT");
        var formatting = page.Formatting; var before = JsonSerializer.Serialize(paragraph);
        using var saved = new MemoryStream(); DocxWriter.Write(document, saved);
        JsonSerializer.Serialize(paragraph).Should().Be(before);
        for (var index = 0; index < runs.Length; index++) paragraph.Runs[index].Should().BeSameAs(runs[index]);
        page.Formatting.Should().BeSameAs(formatting); page.Text.Should().Be(expectedCache); page.FieldLocked.Should().Be(locked);
        using (var zip = new ZipArchive(new MemoryStream(saved.ToArray()), ZipArchiveMode.Read))
        {
            var field = ReadXml(zip, "word/document.xml").Descendants(W + "fldSimple").Should().ContainSingle().Which;
            field.Attribute(W + "instr")!.Value.Trim().Should().Be("PAGE");
            ((string?)field.Attribute(W + "fldLock") is "1" or "true" or "on").Should().Be(locked);
            var text = field.Elements(W + "r").Should().ContainSingle().Which.Elements(W + "t").Should().ContainSingle().Which;
            text.Value.Should().Be(expectedCache);
        }
        saved.Position = 0; var fresh = DocxReader.Read(saved);
        var freshParagraph = fresh.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which;
        freshParagraph.PlainText.Should().Be("LEFT" + expectedCache + "RIGHT");
        var freshPage = freshParagraph.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber);
        freshPage.Text.Should().Be(expectedCache); freshPage.FieldLocked.Should().Be(locked); freshPage.Formatting.Italic.Should().BeTrue();
        JsonSerializer.Serialize(paragraph).Should().Be(before); bytes.Should().Equal(originalBytes);
    }

    private static byte[] NativePackage(bool explicitEmptyText, bool locked)
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", new XElement(C + "Types",
                new XElement(C + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(C + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                new XElement(C + "Override", new XAttribute("PartName", "/word/document.xml"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"))));
            Add(zip, "_rels/.rels", new XElement(R + "Relationships", new XElement(R + "Relationship",
                new XAttribute("Id", "rId1"), new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"),
                new XAttribute("Target", "word/document.xml"))));
            var result = new XElement(W + "r", new XElement(W + "rPr", new XElement(W + "i")));
            if (explicitEmptyText) result.Add(new XElement(W + "t", string.Empty));
            var field = new XElement(W + "fldSimple", new XAttribute(W + "instr", " PAGE "));
            if (locked) field.Add(new XAttribute(W + "fldLock", "1"));
            field.Add(result);
            Add(zip, "word/document.xml", new XElement(W + "document", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
                new XElement(W + "body", new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", "LEFT")),
                    field, new XElement(W + "r", new XElement(W + "t", "RIGHT"))))));
        }
        return bytes.ToArray();
    }
    private static XElement ReadXml(ZipArchive zip, string name)
    { using var stream = zip.GetEntry(name)!.Open(); return XElement.Load(stream); }
    private static void Add(ZipArchive zip, string name, XElement xml)
    { using var stream = zip.CreateEntry(name).Open(); new XDocument(xml).Save(stream); }
}
