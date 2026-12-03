using System.IO.Compression;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class NoteAutomaticReferenceMixedRunTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string OfficeRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TextMarkerTextInsideOneRunPreservesOrderAndRawProperties(bool endnote)
    {
        using var input = Package(endnote);
        var model = DocxReader.Read(input);
        var paragraph = (endnote ? model.Endnotes[1].Content : model.Footnotes[1].Content).Single();
        paragraph.PlainText.Should().Be("before after");
        paragraph.Runs.Should().HaveCount(3);
        paragraph.Runs.Select(run => run.Text).Should().Equal("before ", "", "after");
        paragraph.Runs[1].NoteReferenceMark.Should().Be(endnote
            ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote);
        foreach (var run in paragraph.Runs)
        {
            run.Formatting.FontFamily.Should().Be("Mixed Marker Face");
            run.Formatting.FontSizePt.Should().Be(11);
            run.Formatting.ColorHex.Should().Be("#5A327D");
            run.Formatting.VerticalAlign.Should().Be(VerticalAlign.Baseline);
            run.StyleId.Should().Be("MixedMarkerStyle");
            run.FormatRevision.Should().NotBeNull();
            run.FormatRevision!.PreviousFormatting.ColorHex.Should().Be("#123456");
        }

        using var output = new MemoryStream();
        DocxWriter.Write(model, output); output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        using var stream = zip.GetEntry(NotePart(endnote))!.Open();
        var saved = XDocument.Load(stream);
        var note = saved.Root!.Elements(W + NoteElement(endnote))
            .Single(element => (string?)element.Attribute(W + "id") == "1");
        note.Descendants(W + AutomaticElement(endnote)).Should().ContainSingle();
        var runs = note.Element(W + "p")!.Elements(W + "r").ToArray();
        runs.Should().HaveCount(3);
        runs[0].Element(W + "t")!.Value.Should().Be("before ");
        runs[1].Element(W + AutomaticElement(endnote)).Should().NotBeNull();
        runs[1].Element(W + "t").Should().BeNull();
        runs[2].Element(W + "t")!.Value.Should().Be("after");
        foreach (var run in runs)
        {
            var properties = run.Element(W + "rPr")!;
            Value(properties, "rStyle").Should().Be("MixedMarkerStyle");
            Value(properties, "rFonts", "ascii").Should().Be("Mixed Marker Face");
            Value(properties, "color").Should().Be("5A327D");
            Value(properties, "sz").Should().Be("22");
            properties.Element(W + "vertAlign").Should().BeNull("note-side marks do not force superscript");
            var change = properties.Element(W + "rPrChange");
            change.Should().NotBeNull();
            ((string?)change!.Attribute(W + "author")).Should().Be("Fixture");
            Value(change.Element(W + "rPr")!, "color").Should().Be("123456");
        }
        paragraph.Runs.Select(run => run.Text).Should().Equal("before ", "", "after");
        paragraph.Runs[1].Formatting.ColorHex.Should().Be("#5A327D");
        paragraph.Runs[1].StyleId.Should().Be("MixedMarkerStyle");
    }

    private static MemoryStream Package(bool endnote)
    {
        var properties = new XElement(W + "rPr",
            new XElement(W + "rStyle", new XAttribute(W + "val", "MixedMarkerStyle")),
            new XElement(W + "rFonts", new XAttribute(W + "ascii", "Mixed Marker Face"), new XAttribute(W + "hAnsi", "Mixed Marker Face")),
            new XElement(W + "color", new XAttribute(W + "val", "5A327D")),
            new XElement(W + "sz", new XAttribute(W + "val", "22")),
            new XElement(W + "rPrChange", new XAttribute(W + "id", "7"), new XAttribute(W + "author", "Fixture"),
                new XAttribute(W + "date", "2026-01-01T00:00:00Z"),
                new XElement(W + "rPr", new XElement(W + "color", new XAttribute(W + "val", "123456")))));
        var document = new XElement(W + "document", new XElement(W + "body",
            new XElement(W + "p", new XElement(W + "r", new XElement(W + (endnote ? "endnoteReference" : "footnoteReference"), new XAttribute(W + "id", "1")))),
            new XElement(W + "sectPr")));
        var notes = new XElement(W + (endnote ? "endnotes" : "footnotes"),
            new XElement(W + NoteElement(endnote), new XAttribute(W + "id", "1"),
                new XElement(W + "p", new XElement(W + "r", properties,
                    new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), "before "),
                    new XElement(W + AutomaticElement(endnote)), new XElement(W + "t", "after")))));
        var contentTypes = new XElement(Types + "Types",
            new XElement(Types + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(Types + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
            ContentType("word/document.xml", "document.main"), ContentType(NotePart(endnote), endnote ? "endnotes" : "footnotes"),
            ContentType("word/styles.xml", "styles"));
        var styles = new XElement(W + "styles", new XElement(W + "style", new XAttribute(W + "type", "character"),
            new XAttribute(W + "styleId", "MixedMarkerStyle"), new XElement(W + "name", new XAttribute(W + "val", "Mixed Marker Style"))));
        var result = new MemoryStream();
        using (var zip = new ZipArchive(result, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", contentTypes);
            Add(zip, "_rels/.rels", new XElement(Rel + "Relationships", Relationship("rIdDoc", "officeDocument", "word/document.xml")));
            Add(zip, "word/_rels/document.xml.rels", new XElement(Rel + "Relationships",
                Relationship("rIdNote", endnote ? "endnotes" : "footnotes", endnote ? "endnotes.xml" : "footnotes.xml"),
                Relationship("rIdStyle", "styles", "styles.xml")));
            Add(zip, "word/document.xml", document); Add(zip, NotePart(endnote), notes); Add(zip, "word/styles.xml", styles);
        }
        result.Position = 0; return result;
    }

    private static string AutomaticElement(bool endnote) => endnote ? "endnoteRef" : "footnoteRef";
    private static string NoteElement(bool endnote) => endnote ? "endnote" : "footnote";
    private static string NotePart(bool endnote) => endnote ? "word/endnotes.xml" : "word/footnotes.xml";
    private static string? Value(XElement properties, string element, string attribute = "val") => (string?)properties.Element(W + element)?.Attribute(W + attribute);
    private static XElement ContentType(string part, string kind) => new(Types + "Override", new XAttribute("PartName", "/" + part),
        new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml." + kind + "+xml"));
    private static XElement Relationship(string id, string kind, string target) => new(Rel + "Relationship",
        new XAttribute("Id", id), new XAttribute("Type", OfficeRel + kind), new XAttribute("Target", target));
    private static void Add(ZipArchive zip, string name, XElement root)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open()); root.Save(writer);
    }
}
