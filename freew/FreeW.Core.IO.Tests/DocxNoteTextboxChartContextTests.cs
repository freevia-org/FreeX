using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class DocxNoteTextboxChartContextTests
{
    private static readonly XNamespace W = DocxNoteChartTestPackage.W;
    private static readonly XNamespace R = DocxNoteChartTestPackage.R;
    private static readonly XNamespace A = DocxNoteChartTestPackage.A;
    private static readonly XNamespace Rel = DocxNoteChartTestPackage.Rel;
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
    private static readonly XNamespace V = "urn:schemas-microsoft-com:vml";
    private static readonly XNamespace Cx = "http://schemas.microsoft.com/office/drawing/2014/chartex";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string ChartExRelationship = "http://schemas.microsoft.com/office/2014/relationships/chartEx";
    private const string ChartExContentType = "application/vnd.ms-office.chartex+xml";
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII=");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ModelledChartInEachNoteTextboxKeepsParagraphContextAndSurvivesSave(bool endnote)
    {
        var source = Author(endnote, opaque: false); var original = source.ToArray();
        AssertAuthoredTextboxes(source, endnote);
        var document = DocxNoteChartTestPackage.Read(source);
        AssertParagraphContext(document, endnote);
        foreach (var shape in Textboxes(document, endnote))
        {
            var run = shape.TextParagraphs[0].Runs.Should().ContainSingle().Which;
            run.Chart.Should().NotBeNull(); run.PreservedDrawing.Should().BeNull();
            run.Chart!.Title.Should().Be("OBJECT_LABEL"); run.Chart.WidthPt.Should().Be(90); run.Chart.HeightPt.Should().Be(45);
            run.Chart.StyleId.Should().Be(7);
            run.Chart.Categories.Should().Equal("ALPHA", "BETA");
            run.Chart.Series.Single().Values.Should().Equal(1d, 2.5d);
            run.Control!.Tag.Should().Be("BoxControl");
        }
        var before = Snapshot(document);
        var saved = DocxNoteChartTestPackage.Save(document); // Both textbox representations reach the public writer.
        Snapshot(document).Should().Be(before); source.Should().Equal(original);
        var reopened = DocxNoteChartTestPackage.Read(saved);
        AssertParagraphContext(reopened, endnote);
        var savedCharts = Textboxes(reopened, endnote).SelectMany(shape => shape.TextParagraphs).SelectMany(paragraph => paragraph.Runs)
            .Where(run => run.Chart != null).Select(run => run.Chart!).ToArray();
        savedCharts.Select(chart => chart.Title).Should().Equal("OBJECT_LABEL", "OBJECT_LABEL");
        foreach (var chart in savedCharts)
        {
            chart.WidthPt.Should().Be(90); chart.HeightPt.Should().Be(45); chart.StyleId.Should().Be(7);
            chart.Categories.Should().Equal("ALPHA", "BETA"); chart.Series.Single().Values.Should().Equal(1d, 2.5d);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnsupportedChartInEachNoteTextboxKeepsItsOpaquePartLocalResourceClosure(bool endnote)
    {
        var source = Author(endnote, opaque: true); var original = source.ToArray();
        AssertAuthoredTextboxes(source, endnote);
        var document = DocxNoteChartTestPackage.Read(source);
        AssertParagraphContext(document, endnote);
        var runs = Textboxes(document, endnote).Select(shape => shape.TextParagraphs[0].Runs.Single()).ToArray();
        runs.Should().HaveCount(2);
        foreach (var run in runs)
        {
            run.Chart.Should().BeNull(); run.PreservedDrawing.Should().NotBeNull();
            run.PreservedDrawing!.References.Should().ContainSingle().Which.PreservedPartName.Should().Be("/word/charts/note.xml");
            run.Control!.Tag.Should().Be("BoxControl");
        }
        var closure = new[] { "word/charts/note.xml", "word/charts/_rels/note.xml.rels", "word/media/opaque.png" };
        foreach (var path in closure)
            document.Preserved.Parts.Should().ContainSingle(part => part.PartName == "/" + path).Which.Bytes.Should().Equal(Entry(source, path));
        var before = Snapshot(document);
        var saved = DocxNoteChartTestPackage.Save(document);
        Snapshot(document).Should().Be(before); source.Should().Equal(original);
        foreach (var path in closure) Entry(saved, path).Should().Equal(Entry(source, path));
        using (var zip = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read))
        {
            var note = DocxNoteChartTestPackage.Part(zip, DocxNoteChartTestPackage.NotePart(endnote));
            var references = note.Descendants(Cx + "chart").ToArray(); references.Should().HaveCount(2);
            var relations = DocxNoteChartTestPackage.Part(zip, "word/_rels/" + (endnote ? "endnotes" : "footnotes") + ".xml.rels");
            foreach (var reference in references)
            {
                reference.Ancestors(W + "txbxContent").Should().ContainSingle();
                var relation = relations.Root!.Elements(Rel + "Relationship").Single(item => (string?)item.Attribute("Id") == (string?)reference.Attribute(R + "id"));
                relation.Attribute("Type")!.Value.Should().Be(ChartExRelationship);
                new Uri(new Uri("https://package.invalid/" + DocxNoteChartTestPackage.NotePart(endnote)), relation.Attribute("Target")!.Value)
                    .AbsolutePath.Should().Be("/word/charts/note.xml");
            }
        }
        var reopened = DocxNoteChartTestPackage.Read(saved);
        AssertParagraphContext(reopened, endnote);
        foreach (var path in closure)
            reopened.Preserved.Parts.Should().ContainSingle(part => part.PartName == "/" + path).Which.Bytes.Should().Equal(Entry(source, path));
        Textboxes(reopened, endnote).SelectMany(shape => shape.TextParagraphs).SelectMany(paragraph => paragraph.Runs)
            .Where(run => run.PreservedDrawing != null).Should().HaveCount(2);
    }

    private static Shape[] Textboxes(TextDocument document, bool endnote) =>
        (endnote ? document.Endnotes[47].Content : document.Footnotes[47].Content)
            .SelectMany(paragraph => paragraph.Runs).Where(run => run.Shape != null).Select(run => run.Shape!).ToArray();
    private static void AssertParagraphContext(TextDocument document, bool endnote)
    {
        document.DefaultParagraph.SpaceAfterPt.Should().Be(9, "the package explicitly declares this document default");
        var roots = endnote ? document.Endnotes[47].Content : document.Footnotes[47].Content;
        roots.Should().HaveCount(2, "only the two outer textbox paragraphs belong to the note root");
        foreach (var root in roots) root.Runs.Should().ContainSingle().Which.Shape.Should().NotBeNull();
        var shapes = Textboxes(document, endnote); shapes.Should().HaveCount(2);
        roots.Should().NotContain(root => shapes.Any(shape => shape.TextParagraphs.Any(inner => ReferenceEquals(inner, root))),
            "a textbox's inner paragraph must not also be a note root");
        for (var index = 0; index < shapes.Length; index++)
        {
            shapes[index].WidthPt.Should().Be(150); shapes[index].HeightPt.Should().Be(90);
            var paragraphs = shapes[index].TextParagraphs; paragraphs.Should().HaveCount(2);
            var first = paragraphs[0]; first.StyleId.Should().Be(index == 0 ? "BoxWPS" : "BoxVML");
            first.Formatting.SpaceBeforePt.Should().Be(3); first.Formatting.SpaceAfterPt.Should().Be(7);
            first.BookmarkBoundaries.Select(boundary => boundary.RunIndex).Should().Equal(0, 1);
            first.BookmarkBoundaries[0].Name.Should().Be(index == 0 ? "WpsRange" : "VmlRange");
            first.BookmarkBoundaries[0].PairKey.Should().Be(first.BookmarkBoundaries[1].PairKey);
            paragraphs[1].PlainText.Should().Be("INHERITED_TEXT");
            paragraphs[1].Formatting.SpaceAfterPt.Should().Be(9, "nested paragraphs inherit the actual owning document's defaults");
            first.Runs.Should().ContainSingle().Which.Control.Should().NotBeNull();
            first.Runs[0].Control!.Tag.Should().Be("BoxControl");
        }
    }

    private static byte[] Author(bool endnote, bool opaque)
    {
        var source = DocxNoteChartTestPackage.Author(endnote ? "endnote" : "footnote", metadata: false);
        var parts = ReadParts(source); var notePath = DocxNoteChartTestPackage.NotePart(endnote);
        var noteXml = XDocument.Load(new MemoryStream(parts[notePath]));
        var note = noteXml.Root!.Elements(W + (endnote ? "endnote" : "footnote")).Single();
        var chartRun = new XElement(note.Descendants(W + "r").Single(item => item.Element(W + "drawing") != null));
        if (opaque)
        {
            var reference = chartRun.Descendants(DocxNoteChartTestPackage.C + "chart").Single();
            // The independently parsed leaf carries its old default xmlns. Retaining that
            // declaration after changing XName makes the fixture itself impossible to serialize.
            reference.Attributes().Where(attribute => attribute.IsNamespaceDeclaration).Remove();
            reference.Name = Cx + "chart";
            chartRun.Descendants(A + "graphicData").Single().SetAttributeValue("uri", Cx.NamespaceName);
        }
        XElement Inner(bool vml) => new(W + "txbxContent",
            new XElement(W + "p", new XElement(W + "pPr", new XElement(W + "pStyle", new XAttribute(W + "val", vml ? "BoxVML" : "BoxWPS")),
                    new XElement(W + "spacing", new XAttribute(W + "before", 60), new XAttribute(W + "after", 140))),
                new XElement(W + "bookmarkStart", new XAttribute(W + "id", vml ? 2 : 1), new XAttribute(W + "name", vml ? "VmlRange" : "WpsRange")),
                new XElement(W + "sdt", new XElement(W + "sdtPr", new XElement(W + "richText"), new XElement(W + "tag", new XAttribute(W + "val", "BoxControl"))),
                    new XElement(W + "sdtContent", new XElement(chartRun))),
                new XElement(W + "bookmarkEnd", new XAttribute(W + "id", vml ? 2 : 1))),
            new XElement(W + "p", new XElement(W + "pPr"), new XElement(W + "r", new XElement(W + "t", "INHERITED_TEXT"))));
        var shapeProperties = new XElement(Wps + "spPr",
            new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst")));
        var wsp = new XElement(Wps + "wsp", new XElement(Wps + "cNvSpPr"), shapeProperties,
            new XElement(Wps + "txbx", Inner(false)), new XElement(Wps + "bodyPr"));
        var inline = new XElement(Wp + "inline", new XElement(Wp + "extent", new XAttribute("cx", 1905000), new XAttribute("cy", 1143000)),
            new XElement(Wp + "docPr", new XAttribute("id", 2), new XAttribute("name", "TextBox")),
            new XElement(A + "graphic", new XElement(A + "graphicData", new XAttribute("uri", Wps.NamespaceName), wsp)));
        var wps = new XElement(W + "p", new XElement(W + "r", new XElement(W + "drawing", inline)));
        var vml = new XElement(W + "p", new XElement(W + "r", new XElement(W + "pict",
            new XElement(V + "shape", new XAttribute("id", "BoxVML"), new XAttribute("style", "width:150pt;height:90pt"),
                new XElement(V + "textbox", Inner(true))))));
        note.ReplaceNodes(wps, vml); parts[notePath] = Bytes(noteXml);

        var styles = new XElement(W + "styles", new XElement(W + "docDefaults", new XElement(W + "pPrDefault",
            new XElement(W + "pPr", new XElement(W + "spacing", new XAttribute(W + "after", 180))))),
            new[] { "BoxWPS", "BoxVML" }.Select(id => new XElement(W + "style", new XAttribute(W + "type", "paragraph"), new XAttribute(W + "styleId", id), new XElement(W + "name", new XAttribute(W + "val", id)))));
        parts["word/styles.xml"] = Bytes(new XDocument(styles));
        var docRelations = XDocument.Load(new MemoryStream(parts["word/_rels/document.xml.rels"]));
        docRelations.Root!.Add(Relation("rIdStyles", DocxNoteChartTestPackage.OfficeRel + "styles", "styles.xml"));
        parts["word/_rels/document.xml.rels"] = Bytes(docRelations);
        var types = XDocument.Load(new MemoryStream(parts["[Content_Types].xml"]));
        types.Root!.Add(new XElement(Types + "Override", new XAttribute("PartName", "/word/styles.xml"),
            new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml")));
        if (opaque)
        {
            var localRelationsPath = "word/_rels/" + Path.GetFileName(notePath) + ".rels";
            var localRelations = XDocument.Load(new MemoryStream(parts[localRelationsPath]));
            localRelations.Root!.Elements().Single().SetAttributeValue("Type", ChartExRelationship); parts[localRelationsPath] = Bytes(localRelations);
            types.Root.Elements().Single(item => (string?)item.Attribute("PartName") == "/word/charts/note.xml").SetAttributeValue("ContentType", ChartExContentType);
            types.Root.Add(new XElement(Types + "Default", new XAttribute("Extension", "png"), new XAttribute("ContentType", "image/png")));
            parts["word/charts/note.xml"] = Bytes(new XDocument(new XElement(Cx + "chartSpace",
                new XElement(Cx + "chartData", new XElement(Cx + "data", new XAttribute("id", 0))),
                new XElement(Cx + "chart", new XElement(Cx + "plotArea", new XElement(Cx + "plotAreaRegion",
                    new XElement(Cx + "series", new XAttribute("layoutId", "waterfall"), new XElement(Cx + "dataPt", new XAttribute("idx", 0), new XAttribute(R + "embed", "rIdImage")))))))));
            parts["word/charts/_rels/note.xml.rels"] = Bytes(new XDocument(new XElement(Rel + "Relationships",
                Relation("rIdImage", DocxNoteChartTestPackage.OfficeRel + "image", "../media/opaque.png"))));
            parts["word/media/opaque.png"] = Png.ToArray();
        }
        parts["[Content_Types].xml"] = Bytes(types);
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var pair in parts) { using var stream = archive.CreateEntry(pair.Key).Open(); stream.Write(pair.Value); }
        return output.ToArray();
    }
    private static void AssertAuthoredTextboxes(byte[] bytes, bool endnote)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var note = DocxNoteChartTestPackage.Part(zip, DocxNoteChartTestPackage.NotePart(endnote));
        note.Descendants(Wps + "txbx").Should().ContainSingle(); note.Descendants(V + "textbox").Should().ContainSingle();
        note.Descendants(W + "txbxContent").Should().HaveCount(2);
        note.Descendants(W + "sdt").Should().HaveCount(2);
        note.Descendants(W + "spacing").Select(item => (string?)item.Attribute(W + "after")).Should().Equal("140", "140");
    }
    private static Dictionary<string, byte[]> ReadParts(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        return zip.Entries.ToDictionary(entry => entry.FullName, entry => { using var input = entry.Open(); using var output = new MemoryStream(); input.CopyTo(output); return output.ToArray(); });
    }
    private static byte[] Entry(byte[] bytes, string path) => ReadParts(bytes)[path];
    private static byte[] Bytes(XDocument document) { using var output = new MemoryStream(); document.Save(output); return output.ToArray(); }
    private static XElement Relation(string id, string type, string target) => new(Rel + "Relationship", new XAttribute("Id", id), new XAttribute("Type", type), new XAttribute("Target", target));
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { Body = document.Blocks.Cast<object>().ToArray(), Footnotes = document.Footnotes.OrderBy(pair => pair.Key).ToArray(), Endnotes = document.Endnotes.OrderBy(pair => pair.Key).ToArray(), Parts = document.Preserved.Parts });
}
