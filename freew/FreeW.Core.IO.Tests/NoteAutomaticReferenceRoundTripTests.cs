using System.IO.Compression;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class NoteAutomaticReferenceRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string OfficeRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
    private const string NoteStyle = "NoteAutomaticReferenceStyle";
    private const string BodyStyle = "BodyReferenceStyle";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectAutomaticMarkerPropertiesRoundTripIndependentlyOfBodyReferenceAndParagraphMark(bool endnote)
    {
        var result = RoundTrip(endnote, "direct");
        AssertIndependentControls(result, endnote);
        var marker = AutomaticMarker(result.Note, endnote);
        var properties = marker.Parent!.Element(W + "rPr");

        properties.Should().NotBeNull("the authored note-side marker run has its own direct properties");
        Value(properties!, "rFonts", "ascii").Should().Be("Note Marker Face");
        Value(properties!, "rFonts", "hAnsi").Should().Be("Note Marker Face");
        Value(properties!, "color").Should().Be("943634");
        Value(properties!, "sz").Should().Be("38");
        Value(properties!, "vertAlign").Should().Be("superscript");
        properties!.Element(W + "rStyle").Should().BeNull("this fixture authors direct properties, not a style reference");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StyleOnlyAutomaticMarkerRetainsItsStyleReferenceWithoutMaterializingDirectProperties(bool endnote)
    {
        var result = RoundTrip(endnote, "style");
        AssertIndependentControls(result, endnote);
        result.Model.Styles[NoteStyle].Type.Should().Be(StyleType.Character);
        var savedStyle = result.Styles.Root!.Elements(W + "style")
            .Should().ContainSingle(style => (string?)style.Attribute(W + "styleId") == NoteStyle).Which;
        Value(savedStyle.Element(W + "rPr")!, "sz").Should().Be("26");
        var properties = AutomaticMarker(result.Note, endnote).Parent!.Element(W + "rPr");

        properties.Should().NotBeNull("the authored marker's style reference belongs to its own run");
        Value(properties!, "rStyle").Should().Be(NoteStyle);
        properties!.Element(W + "rFonts").Should().BeNull();
        properties!.Element(W + "color").Should().BeNull();
        properties!.Element(W + "sz").Should().BeNull();
        properties!.Element(W + "vertAlign").Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AutomaticMarkerPreservesItsNoninitialParagraphAndRunPosition(bool endnote)
    {
        var result = RoundTrip(endnote, "position");
        AssertIndependentControls(result, endnote);
        var paragraphs = result.Note.Root!.Elements(W + NoteElement(endnote))
            .Single(note => (string?)note.Attribute(W + "id") == "1").Elements(W + "p").ToArray();
        var marker = AutomaticMarker(result.Note, endnote);

        marker.Ancestors(W + "p").Single().Should().BeSameAs(paragraphs[1],
            "the authored marker occurs in the second note paragraph, not at the start of the first");
        var markerRun = marker.Parent!;
        string.Concat(markerRun.ElementsBeforeSelf().DescendantsAndSelf(W + "t").Select(text => text.Value))
            .Should().Be("before ");
        string.Concat(markerRun.ElementsAfterSelf().DescendantsAndSelf(W + "t").Select(text => text.Value))
            .Should().Be("after");
        Text(paragraphs[0]).Should().Be("leading paragraph");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BareInitialAutomaticMarkerRemainsBareAndUnique(bool endnote)
    {
        var result = RoundTrip(endnote, "bare");
        AssertIndependentControls(result, endnote);
        var marker = AutomaticMarker(result.Note, endnote);

        var markerRun = marker.Parent!;
        markerRun.Element(W + "rPr").Should().BeNull("an unformatted marker must not borrow other run properties");
        markerRun.ElementsBeforeSelf(W + "r").Should().BeEmpty();
        string.Concat(markerRun.ElementsAfterSelf(W + "r").SelectMany(run => run.Elements(W + "t"))
            .Select(text => text.Value)).Should().Be("before after");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AbsentAutomaticMarkerRemainsAbsentDespiteTheBodyReference(bool endnote)
    {
        var result = RoundTrip(endnote, "absent");
        AssertIndependentControls(result, endnote);

        result.Note.Descendants(W + AutomaticElement(endnote)).Should().BeEmpty();
        HasAutomaticMarker(result.Model, endnote).Should().BeFalse();
    }

    private sealed record Result(TextDocument Model, XDocument Body, XDocument Note, XDocument Styles);

    private static Result RoundTrip(bool endnote, string scenario)
    {
        using var input = Package(endnote, scenario);
        var model = DocxReader.Read(input);
        HasAutomaticMarker(model, endnote).Should().Be(scenario != "absent",
            "the input must reach the existing automatic-marker reader before testing its rewrite");
        var content = endnote ? model.Endnotes[1].Content : model.Footnotes[1].Content;
        content.Select(paragraph => paragraph.PlainText).Should().Equal(scenario == "position"
            ? new[] { "leading paragraph", "before after" } : new[] { "before after" });
        using var output = new MemoryStream(); DocxWriter.Write(model, output); output.Position = 0;
        using var archive = new ZipArchive(output, ZipArchiveMode.Read);
        return new(model, Part(archive, "word/document.xml"), Part(archive, NotePart(endnote)), Part(archive, "word/styles.xml"));
    }

    private static void AssertIndependentControls(Result result, bool endnote)
    {
        var body = result.Model.Blocks.OfType<Paragraph>().Single();
        var bodyReference = body.Runs.Should().ContainSingle(run => endnote ? run.EndnoteId == 1 : run.FootnoteId == 1).Which;
        bodyReference.StyleId.Should().Be(BodyStyle);
        bodyReference.Formatting.FontFamily.Should().Be("Body Reference Face");
        bodyReference.Formatting.FontSizePt.Should().Be(9);
        bodyReference.Formatting.ColorHex.Should().Be("#405060");
        bodyReference.Formatting.VerticalAlign.Should().Be(VerticalAlign.Superscript);
        var savedBody = result.Body.Descendants(W + BodyElement(endnote)).Should().ContainSingle().Which.Parent!.Element(W + "rPr")!;
        Value(savedBody, "rStyle").Should().Be(BodyStyle);
        Value(savedBody, "rFonts", "ascii").Should().Be("Body Reference Face");
        Value(savedBody, "color").Should().Be("405060");
        Value(savedBody, "sz").Should().Be("18");
        Value(savedBody, "vertAlign").Should().Be("superscript");
        var paragraphs = endnote ? result.Model.Endnotes[1].Content : result.Model.Footnotes[1].Content;
        var paragraph = paragraphs.Should().ContainSingle(item => item.PlainText == "before after").Which;
        paragraph.MarkFormatting.Should().NotBeNull();
        var mark = paragraph.MarkFormatting!;
        mark.FontFamily.Should().Be("Paragraph Mark Face");
        mark.FontSizePt.Should().Be(14);
        mark.ColorHex.Should().Be("#446688");
        var savedMark = result.Note.Descendants(W + "p").Should().ContainSingle(item => Text(item) == "before after")
            .Which.Element(W + "pPr")!.Element(W + "rPr")!;
        Value(savedMark, "rFonts", "ascii").Should().Be("Paragraph Mark Face");
        Value(savedMark, "color").Should().Be("446688");
        Value(savedMark, "sz").Should().Be("28");
    }

    private static MemoryStream Package(bool endnote, string scenario)
    {
        var markerProperties = scenario switch
        {
            "direct" => Properties("Note Marker Face", "943634", "38", superscript: true),
            "style" => new XElement(W + "rPr", new XElement(W + "rStyle", new XAttribute(W + "val", NoteStyle))),
            _ => null,
        };
        var noteParagraph = new XElement(W + "p",
            new XElement(W + "pPr", Properties("Paragraph Mark Face", "446688", "28")));
        var marker = new XElement(W + "r", markerProperties, new XElement(W + AutomaticElement(endnote)));
        if (scenario is not ("position" or "absent")) noteParagraph.Add(marker);
        noteParagraph.Add(TextRun("before "));
        if (scenario == "position") noteParagraph.Add(marker);
        noteParagraph.Add(TextRun("after"));
        var note = new XElement(W + NoteElement(endnote), new XAttribute(W + "id", 1));
        if (scenario == "position") note.Add(new XElement(W + "p", TextRun("leading paragraph")));
        note.Add(noteParagraph);
        var bodyProperties = Properties("Body Reference Face", "405060", "18", superscript: true);
        bodyProperties.AddFirst(new XElement(W + "rStyle", new XAttribute(W + "val", BodyStyle)));
        var body = new XElement(W + "document", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
            new XElement(W + "body", new XElement(W + "p", TextRun("body "),
                new XElement(W + "r", bodyProperties, new XElement(W + BodyElement(endnote), new XAttribute(W + "id", 1)))),
                new XElement(W + "sectPr")));
        var styles = new XElement(W + "styles", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
            Style(BodyStyle, new XElement(W + "rPr")),
            Style(NoteStyle, Properties("Style Note Face", "CC3377", "26", superscript: true)));
        var contentTypes = new XElement(Types + "Types",
            new XElement(Types + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(Types + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
            ContentType("word/document.xml", "document.main"), ContentType(NotePart(endnote), endnote ? "endnotes" : "footnotes"),
            ContentType("word/styles.xml", "styles"));
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", contentTypes);
            Add(zip, "_rels/.rels", new XElement(Rel + "Relationships", Relationship("rId1", "officeDocument", "word/document.xml")));
            Add(zip, "word/_rels/document.xml.rels", new XElement(Rel + "Relationships",
                Relationship("rIdNote", endnote ? "endnotes" : "footnotes", endnote ? "endnotes.xml" : "footnotes.xml"),
                Relationship("rIdStyles", "styles", "styles.xml")));
            Add(zip, "word/document.xml", body);
            Add(zip, NotePart(endnote), new XElement(W + (endnote ? "endnotes" : "footnotes"),
                new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName), note));
            Add(zip, "word/styles.xml", styles);
        }
        stream.Position = 0; return stream;
    }

    private static XElement Properties(string family, string color, string size, bool superscript = false) =>
        new(W + "rPr", new XElement(W + "rFonts", new XAttribute(W + "ascii", family), new XAttribute(W + "hAnsi", family)),
            new XElement(W + "color", new XAttribute(W + "val", color)), new XElement(W + "sz", new XAttribute(W + "val", size)),
            superscript ? new XElement(W + "vertAlign", new XAttribute(W + "val", "superscript")) : null);
    private static XElement Style(string id, XElement properties) => new(W + "style",
        new XAttribute(W + "type", "character"), new XAttribute(W + "styleId", id),
        new XElement(W + "name", new XAttribute(W + "val", id)), properties);
    private static XElement TextRun(string text) => new(W + "r", new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), text));
    private static XElement ContentType(string part, string kind) => new(Types + "Override", new XAttribute("PartName", "/" + part),
        new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml." + kind + "+xml"));
    private static XElement Relationship(string id, string kind, string target) => new(Rel + "Relationship",
        new XAttribute("Id", id), new XAttribute("Type", OfficeRel + kind), new XAttribute("Target", target));
    private static bool HasAutomaticMarker(TextDocument model, bool endnote) => endnote
        ? model.Endnotes[1].HasAutomaticReferenceMark : model.Footnotes[1].HasAutomaticReferenceMark;
    private static string AutomaticElement(bool endnote) => endnote ? "endnoteRef" : "footnoteRef";
    private static string BodyElement(bool endnote) => endnote ? "endnoteReference" : "footnoteReference";
    private static string NoteElement(bool endnote) => endnote ? "endnote" : "footnote";
    private static string NotePart(bool endnote) => endnote ? "word/endnotes.xml" : "word/footnotes.xml";
    private static XElement AutomaticMarker(XDocument note, bool endnote) => note.Descendants(W + AutomaticElement(endnote)).Should().ContainSingle().Which;
    private static string? Value(XElement properties, string element, string attribute = "val") => (string?)properties.Element(W + element)?.Attribute(W + attribute);
    private static string Text(XElement paragraph) => string.Concat(paragraph.Descendants(W + "t").Select(text => text.Value));
    private static void Add(ZipArchive zip, string name, XElement root)
    {
        using var output = new StreamWriter(zip.CreateEntry(name).Open()); root.Save(output);
    }
    private static XDocument Part(ZipArchive zip, string name)
    {
        using var input = zip.GetEntry(name)!.Open(); return XDocument.Load(input);
    }
}
