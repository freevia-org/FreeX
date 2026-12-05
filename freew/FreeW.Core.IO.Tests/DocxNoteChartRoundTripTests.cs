using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class DocxNoteChartRoundTripTests
{
    public static IEnumerable<object[]> Locations() =>
        from endnote in new[] { false, true }
        from location in new[] { "legacy", "ordered", "cell", "depth2" }
        select new object[] { endnote, location };

    [Theory]
    [MemberData(nameof(Locations))]
    public void ActualNoteChartSurvivesTwoSavesAndAnUnrelatedNoteEdit(bool endnote, string location)
    {
        var fixture = Create(endnote, location);
        var before = Snapshot(fixture.Document);
        var originalRuns = fixture.ChartParagraph.Runs.ToArray();
        fixture.ChartParagraph.Runs[1].Chart.Should().BeSameAs(fixture.Chart);
        fixture.ChartParagraph.BookmarkBoundaries.Select(boundary => boundary.RunIndex).Should().Equal(1, 2);
        var first = DocxNoteChartTestPackage.Save(fixture.Document); // Writer admission is a distinct stage.
        Snapshot(fixture.Document).Should().Be(before);
        fixture.ChartParagraph.Runs.Should().Equal(originalRuns);
        AssertPackage(first, endnote, "OBJECT_LABEL");

        var read = DocxNoteChartTestPackage.Read(first);
        AssertModel(read, endnote, location, "UNRELATED");
        var chartParagraph = Content(read, endnote).Single(paragraph => paragraph.Runs.Any(run => run.Chart is not null));
        var chart = chartParagraph.Runs.Single(run => run.Chart is not null).Chart;
        Content(read, endnote).Single(paragraph => paragraph.PlainText == "UNRELATED").Runs[0].Text = "EDITED";
        var beforeSecondSave = Snapshot(read);
        var second = DocxNoteChartTestPackage.Save(read);
        Snapshot(read).Should().Be(beforeSecondSave);
        chartParagraph.Runs.Single(run => run.Chart is not null).Chart.Should().BeSameAs(chart);
        AssertPackage(second, endnote, "OBJECT_LABEL");
        AssertModel(DocxNoteChartTestPackage.Read(second), endnote, location, "EDITED");
        Snapshot(fixture.Document).Should().Be(before, "a save/read/edit must not mutate the source graph");
    }

    [Fact]
    public void BodyFootnoteAndEndnoteChartsHaveIndependentLocalRelationshipsAndCompleteWorkbooks()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var body = new Paragraph(); body.Runs.Add(Run.FromChart(Chart("BODY_CHART"))); document.Blocks.Add(body);
        foreach (var endnote in new[] { false, true })
        {
            var paragraph = new Paragraph(); paragraph.Runs.Add(Run.FromChart(Chart(endnote ? "END_CHART" : "FOOT_CHART")));
            AddNote(document, endnote, [paragraph], ordered: false);
        }
        var before = Snapshot(document);
        var bytes = DocxNoteChartTestPackage.Save(document);
        Snapshot(document).Should().Be(before);
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        archive.Entries.Select(entry => entry.FullName).Should().OnlyHaveUniqueItems();
        var paths = new[]
        {
            AssertChartResource(archive, "word/document.xml", "BODY_CHART"),
            AssertChartResource(archive, "word/footnotes.xml", "FOOT_CHART"),
            AssertChartResource(archive, "word/endnotes.xml", "END_CHART"),
        };
        paths.Should().OnlyHaveUniqueItems("different chart payloads must not alias one package part");
        var documentRelationships = DocxNoteChartTestPackage.Part(archive, "word/_rels/document.xml.rels");
        documentRelationships.Root!.Elements(DocxNoteChartTestPackage.Rel + "Relationship")
            .Where(item => (string?)item.Attribute("Type") == DocxNoteChartTestPackage.OfficeRel + "chart")
            .Should().ContainSingle("note chart relationships belong to the note parts");
        var reopened = DocxNoteChartTestPackage.Read(bytes);
        reopened.Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!.Title.Should().Be("BODY_CHART");
        Content(reopened, false).Single().Runs.Single(run => run.Chart is not null).Chart!.Title.Should().Be("FOOT_CHART");
        Content(reopened, true).Single().Runs.Single(run => run.Chart is not null).Chart!.Title.Should().Be("END_CHART");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndependentlyAuthoredNoteChartUsesItsOwnRelationshipEvenWhenTheBodyReusesTheId(bool endnote)
    {
        var bytes = DocxNoteChartTestPackage.Author(endnote ? "endnote" : "footnote", metadata: false);
        using (var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        {
            var body = DocxNoteChartTestPackage.Part(archive, "word/document.xml");
            var note = DocxNoteChartTestPackage.Part(archive, DocxNoteChartTestPackage.NotePart(endnote));
            body.Descendants(DocxNoteChartTestPackage.C + "chart").Single().Attribute(DocxNoteChartTestPackage.R + "id")!.Value.Should().Be("rIdShared");
            note.Descendants(DocxNoteChartTestPackage.C + "chart").Single().Attribute(DocxNoteChartTestPackage.R + "id")!.Value.Should().Be("rIdShared");
        }
        var document = DocxNoteChartTestPackage.Read(bytes);
        document.Paragraphs.Single(paragraph => paragraph.Runs.Any(run => run.Chart is not null))
            .Runs.Single(run => run.Chart is not null).Chart!.Title.Should().Be("BODY_CHART");
        var noteRun = Content(document, endnote).Single().Runs.Single(run => run.Chart is not null);
        AssertChart(noteRun.Chart!, "OBJECT_LABEL");
        noteRun.PreservedDrawing.Should().BeNull("this is a supported editable column chart, not an opaque fallback");
    }

    private sealed record Fixture(TextDocument Document, Paragraph ChartParagraph, Chart Chart);
    private static Fixture Create(bool endnote, string location)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks[0].Should().BeOfType<Paragraph>().Which.Runs.Add(endnote ? Run.EndnoteReference(47) : Run.FootnoteReference(47));
        var marker = new Paragraph("NOTE_MARK");
        marker.Runs.Insert(0, new Run(string.Empty, RunFormatting.Default with { FontSizePt = 7, ColorHex = "#814488" })
        { NoteReferenceMark = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote });
        var paragraph = new Paragraph("LEFT")
        {
            StyleId = "Normal",
            BlockCustomXml = location == "legacy" ? null : new("ChartEnvelope", "urn:fixture:chart"),
        };
        var chart = Chart("OBJECT_LABEL"); paragraph.Runs.Add(Run.FromChart(chart)); paragraph.Runs.Add(new Run("RIGHT"));
        paragraph.BookmarkNames.Add("ChartRange");
        paragraph.BookmarkBoundaries.Add(new("chart-range", BookmarkBoundaryKind.Start, 1, "ChartRange"));
        paragraph.BookmarkBoundaries.Add(new("chart-range", BookmarkBoundaryKind.End, 2));
        var trailing = new Paragraph("UNRELATED");
        IReadOnlyList<Block> roots;
        if (location == "legacy") roots = [marker, paragraph, trailing];
        else if (location == "ordered") roots = [marker, paragraph, Table.Create(1, 1), trailing];
        else
        {
            var outer = Table.Create(1, 1); var cell = outer.Rows[0].Cells[0];
            if (location == "cell") { cell.Paragraphs.Clear(); cell.Paragraphs.Add(paragraph); }
            else
            {
                cell.Paragraphs.Clear(); cell.Paragraphs.AddRange([new Paragraph("OUTER_BEFORE"), new Paragraph("OUTER_AFTER")]);
                var middle = Table.Create(1, 1); cell.NestedTables.Add(middle); cell.NestedTableParagraphOffsets.Add(1);
                var innerCell = middle.Rows[0].Cells[0];
                innerCell.Paragraphs.Clear(); innerCell.Paragraphs.AddRange([new Paragraph("MIDDLE_BEFORE"), new Paragraph("MIDDLE_AFTER")]);
                var leaf = Table.Create(1, 1); innerCell.NestedTables.Add(leaf); innerCell.NestedTableParagraphOffsets.Add(1);
                leaf.Rows[0].Cells[0].Paragraphs.Clear(); leaf.Rows[0].Cells[0].Paragraphs.Add(paragraph);
            }
            roots = [marker, outer, trailing];
        }
        AddNote(document, endnote, roots, location != "legacy");
        return new(document, paragraph, chart);
    }

    private static void AddNote(TextDocument document, bool endnote, IReadOnlyList<Block> roots, bool ordered)
    {
        if (endnote)
        {
            var note = ordered ? Endnote.FromOrderedBlocks(47, roots) : new Endnote(47);
            if (!ordered) note.Content.AddRange(roots.Cast<Paragraph>());
            note.HasAutomaticReferenceMark = false; document.Endnotes[47] = note;
        }
        else
        {
            var note = ordered ? Footnote.FromOrderedBlocks(47, roots) : new Footnote(47);
            if (!ordered) note.Content.AddRange(roots.Cast<Paragraph>());
            note.HasAutomaticReferenceMark = false; document.Footnotes[47] = note;
        }
    }

    private static Chart Chart(string title)
    {
        var chart = FreeW.Core.Model.Chart.Create(ChartKind.Column, ["ALPHA", "BETA"], [1d, 2.5d], "SERIES", title);
        chart.WidthPt = 90; chart.HeightPt = 45; chart.StyleId = 7; return chart;
    }
    private static IReadOnlyList<Paragraph> Content(TextDocument document, bool endnote) =>
        endnote ? document.Endnotes[47].Content : document.Footnotes[47].Content;
    private static void AssertChart(Chart chart, string title)
    {
        chart.Kind.Should().Be(ChartKind.Column); chart.Title.Should().Be(title);
        chart.WidthPt.Should().Be(90); chart.HeightPt.Should().Be(45); chart.StyleId.Should().Be(7);
        chart.Categories.Should().Equal("ALPHA", "BETA");
        var series = chart.Series.Should().ContainSingle().Which;
        series.Name.Should().Be("SERIES"); series.Values.Should().Equal(1d, 2.5d);
    }
    private static void AssertModel(TextDocument document, bool endnote, string location, string trailing)
    {
        var paragraphs = Content(document, endnote);
        var paragraph = paragraphs.Should().ContainSingle(item => item.Runs.Any(run => run.Chart != null)).Which;
        paragraph.StyleId.Should().Be("Normal");
        if (location != "legacy") paragraph.BlockCustomXml!.Element.Should().Be("ChartEnvelope");
        paragraph.Runs.Select(run => run.Text).Should().Equal("LEFT", string.Empty, "RIGHT");
        AssertChart(paragraph.Runs[1].Chart!, "OBJECT_LABEL");
        var boundaries = paragraph.BookmarkBoundaries;
        boundaries.Select(boundary => boundary.RunIndex).Should().Equal(1, 2);
        boundaries.Select(boundary => boundary.Kind).Should().Equal(BookmarkBoundaryKind.Start, BookmarkBoundaryKind.End);
        boundaries[0].Name.Should().Be("ChartRange"); boundaries[0].PairKey.Should().Be(boundaries[1].PairKey);
        var mark = paragraphs.SelectMany(item => item.Runs).Should().ContainSingle(run => run.NoteReferenceMark != null).Which;
        mark.NoteReferenceMark.Should().Be(endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote);
        mark.Formatting.FontSizePt.Should().Be(7); mark.Formatting.ColorHex.Should().Be("#814488");
        paragraphs.Should().ContainSingle(item => item.PlainText == trailing);
        if (location == "depth2")
        {
            var roots = endnote ? document.Endnotes[47].OrderedBlocks! : document.Footnotes[47].OrderedBlocks!;
            var cell = roots.OfType<Table>().Single().Rows[0].Cells[0];
            cell.Paragraphs.Select(item => item.PlainText).Should().Equal("OUTER_BEFORE", "OUTER_AFTER");
            cell.NestedTableParagraphOffsets.Should().Equal(1);
            var middle = cell.NestedTables.Single().Rows[0].Cells[0];
            middle.Paragraphs.Select(item => item.PlainText).Should().Equal("MIDDLE_BEFORE", "MIDDLE_AFTER");
            middle.NestedTableParagraphOffsets.Should().Equal(1);
            middle.NestedTables.Single().Rows[0].Cells[0].Paragraphs.Single().Should().BeSameAs(paragraph);
        }
    }
    private static void AssertPackage(byte[] bytes, bool endnote, string title)
    {
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        AssertChartResource(archive, DocxNoteChartTestPackage.NotePart(endnote), title);
        var note = DocxNoteChartTestPackage.Part(archive, DocxNoteChartTestPackage.NotePart(endnote));
        var start = note.Descendants(DocxNoteChartTestPackage.W + "bookmarkStart")
            .Single(item => (string?)item.Attribute(DocxNoteChartTestPackage.W + "name") == "ChartRange");
        var end = note.Descendants(DocxNoteChartTestPackage.W + "bookmarkEnd").Single(item =>
            (string?)item.Attribute(DocxNoteChartTestPackage.W + "id") == (string?)start.Attribute(DocxNoteChartTestPackage.W + "id"));
        start.Parent.Should().BeSameAs(end.Parent);
        var children = start.Parent!.Elements().ToArray();
        var drawing = start.Parent.Descendants(DocxNoteChartTestPackage.W + "drawing").Single().Parent!;
        Array.IndexOf(children, start).Should().BeLessThan(Array.IndexOf(children, drawing));
        Array.IndexOf(children, end).Should().BeGreaterThan(Array.IndexOf(children, drawing));
    }
    private static string AssertChartResource(ZipArchive archive, string sourcePart, string title)
    {
        var content = DocxNoteChartTestPackage.Part(archive, sourcePart);
        var reference = content.Descendants(DocxNoteChartTestPackage.C + "chart").Should().ContainSingle().Which;
        var relations = DocxNoteChartTestPackage.Part(archive, "word/_rels/" + Path.GetFileName(sourcePart) + ".rels");
        relations.Root!.Elements().Select(item => (string?)item.Attribute("Id")).Should().OnlyHaveUniqueItems();
        var relation = relations.Root.Elements().Single(item => (string?)item.Attribute("Id") == (string?)reference.Attribute(DocxNoteChartTestPackage.R + "id"));
        relation.Attribute("Type")!.Value.Should().Be(DocxNoteChartTestPackage.OfficeRel + "chart");
        var path = Resolve(sourcePart, relation.Attribute("Target")!.Value);
        var chart = DocxNoteChartTestPackage.Part(archive, path);
        string.Concat(chart.Descendants(DocxNoteChartTestPackage.C + "title").Descendants(DocxNoteChartTestPackage.A + "t").Select(item => item.Value)).Should().Be(title);
        var types = DocxNoteChartTestPackage.Part(archive, "[Content_Types].xml");
        types.Root!.Elements().Should().ContainSingle(item => (string?)item.Attribute("PartName") == "/" + path
            && (string?)item.Attribute("ContentType") == DocxNoteChartTestPackage.ChartContentType);
        var external = chart.Descendants(DocxNoteChartTestPackage.C + "externalData").Should().ContainSingle().Which;
        var chartRelations = DocxNoteChartTestPackage.Part(archive, "word/charts/_rels/" + Path.GetFileName(path) + ".rels");
        var workbookRelation = chartRelations.Root!.Elements().Single(item => (string?)item.Attribute("Id") == (string?)external.Attribute(DocxNoteChartTestPackage.R + "id"));
        workbookRelation.Attribute("Type")!.Value.Should().Be(DocxNoteChartTestPackage.OfficeRel + "package");
        var workbookPath = Resolve(path, workbookRelation.Attribute("Target")!.Value);
        var workbookEntry = archive.GetEntry(workbookPath); workbookEntry.Should().NotBeNull();
        using var workbookStream = workbookEntry!.Open();
        using var workbook = new ZipArchive(workbookStream, ZipArchiveMode.Read);
        workbook.GetEntry("xl/workbook.xml").Should().NotBeNull();
        var sheet = DocxNoteChartTestPackage.Part(workbook, "xl/worksheets/sheet1.xml");
        sheet.Descendants().Where(item => item.Name.LocalName == "v").Select(item => item.Value).Should().Contain("1").And.Contain("2.5");
        types.Root.Elements().Should().ContainSingle(item => (string?)item.Attribute("Extension") == "xlsx"
            && (string?)item.Attribute("ContentType") == "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        return path;
    }
    private static string Resolve(string sourcePart, string target) =>
        Uri.UnescapeDataString(new Uri(new Uri("https://package.invalid/" + sourcePart), target).AbsolutePath.TrimStart('/'));
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { Body = document.Blocks.Cast<object>().ToArray(), Footnotes = document.Footnotes.OrderBy(pair => pair.Key).ToArray(), Endnotes = document.Endnotes.OrderBy(pair => pair.Key).ToArray() });
}

// Small, independently authored OPC fixture: the chart drawing and local relationship deliberately
// reuse the body's relationship ID, so a body-context reader cannot accidentally satisfy the oracle.
internal static class DocxNoteChartTestPackage
{
    internal static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    internal static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    internal static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    internal static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    internal static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    internal const string OfficeRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
    internal const string ChartContentType = "application/vnd.openxmlformats-officedocument.drawingml.chart+xml";
    internal const string Stamp = "2026-01-02T03:04:05Z";
    internal static string NotePart(bool endnote) => endnote ? "word/endnotes.xml" : "word/footnotes.xml";
    internal static byte[] Save(TextDocument document) { using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); return bytes.ToArray(); }
    internal static TextDocument Read(byte[] bytes) { using var stream = new MemoryStream(bytes); return DocxReader.Read(stream); }
    internal static XDocument Part(ZipArchive archive, string name)
    { var entry = archive.GetEntry(name); entry.Should().NotBeNull("resource {0} must exist", name); using var stream = entry!.Open(); return XDocument.Load(stream); }

    internal static byte[] Author(string target, bool metadata)
    {
        var isBody = target == "body"; var endnote = target == "endnote";
        var partName = isBody ? "word/document.xml" : NotePart(endnote);
        using var bytes = new MemoryStream();
        using (var archive = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            var types = new XElement(Types + "Types",
                new XElement(Types + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(Types + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                Type("word/document.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"),
                Type("word/charts/body.xml", ChartContentType));
            if (!isBody) { types.Add(Type(partName, "application/vnd.openxmlformats-officedocument.wordprocessingml." + (endnote ? "endnotes" : "footnotes") + "+xml")); types.Add(Type("word/charts/note.xml", ChartContentType)); }
            Add(archive, "[Content_Types].xml", types);
            Add(archive, "_rels/.rels", new XElement(Rel + "Relationships", Relation("rIdDocument", "officeDocument", "word/document.xml")));
            var body = new XElement(W + "body", ChartParagraph(isBody && metadata), new XElement(W + "sectPr"));
            var documentRelations = new XElement(Rel + "Relationships", Relation("rIdShared", "chart", "charts/body.xml"));
            if (!isBody)
            {
                body.AddFirst(new XElement(W + "p", new XElement(W + "r", new XElement(W + (endnote ? "endnoteReference" : "footnoteReference"), new XAttribute(W + "id", 47)))));
                documentRelations.Add(Relation("rIdNote", endnote ? "endnotes" : "footnotes", Path.GetFileName(partName)));
                Add(archive, partName, new XElement(W + (endnote ? "endnotes" : "footnotes"),
                    new XElement(W + (endnote ? "endnote" : "footnote"), new XAttribute(W + "id", 47), ChartParagraph(metadata))));
                Add(archive, "word/_rels/" + Path.GetFileName(partName) + ".rels", new XElement(Rel + "Relationships", Relation("rIdShared", "chart", "charts/note.xml")));
                Add(archive, "word/charts/note.xml", ChartXml("OBJECT_LABEL"));
            }
            Add(archive, "word/document.xml", new XElement(W + "document", body));
            Add(archive, "word/_rels/document.xml.rels", documentRelations);
            Add(archive, "word/charts/body.xml", ChartXml(isBody ? "OBJECT_LABEL" : "BODY_CHART"));
        }
        return bytes.ToArray();
    }
    private static XElement ChartParagraph(bool metadata)
    {
        var run = new XElement(W + "r",
            metadata ? new XElement(W + "rPr", new XElement(W + "rStyle", new XAttribute(W + "val", "ChartCharacter")),
                new XElement(W + "b"), new XElement(W + "color", new XAttribute(W + "val", "462A7E")), new XElement(W + "sz", new XAttribute(W + "val", 26)),
                new XElement(W + "rPrChange", new XAttribute(W + "id", 11), new XAttribute(W + "author", "Reviewer"), new XAttribute(W + "date", Stamp),
                    new XElement(W + "rPr", new XElement(W + "b", new XAttribute(W + "val", 0)), new XElement(W + "sz", new XAttribute(W + "val", 22))))) : null,
            new XElement(W + "drawing", new XElement(Wp + "inline", new XElement(Wp + "extent", new XAttribute("cx", 1143000), new XAttribute("cy", 571500)),
                new XElement(Wp + "docPr", new XAttribute("id", 1), new XAttribute("name", "Chart")),
                new XElement(A + "graphic", new XElement(A + "graphicData", new XAttribute("uri", C.NamespaceName),
                    new XElement(C + "chart", new XAttribute(R + "id", "rIdShared")))))));
        return new XElement(W + "p", metadata
            ? new XElement(W + "sdt", new XElement(W + "sdtPr", new XElement(W + "richText"), new XElement(W + "tag", new XAttribute(W + "val", "ChartControl"))),
                new XElement(W + "sdtContent", new XElement(W + "ins", new XAttribute(W + "id", 12), new XAttribute(W + "author", "Reviewer"), new XAttribute(W + "date", Stamp), run)))
            : run);
    }
    private static XElement ChartXml(string title)
    {
        var series = new XElement(C + "ser",
            new XElement(C + "idx", new XAttribute("val", 0)), new XElement(C + "order", new XAttribute("val", 0)),
            new XElement(C + "tx", new XElement(C + "strRef", new XElement(C + "f", "Sheet1!$B$1"), Cache("strCache", "SERIES"))),
            new XElement(C + "cat", new XElement(C + "strRef", new XElement(C + "f", "Sheet1!$A$2:$A$3"), Cache("strCache", "ALPHA", "BETA"))),
            new XElement(C + "val", new XElement(C + "numRef", new XElement(C + "f", "Sheet1!$B$2:$B$3"), Cache("numCache", "1", "2.5"))));
        var column = new XElement(C + "barChart", new XElement(C + "barDir", new XAttribute("val", "col")),
            new XElement(C + "grouping", new XAttribute("val", "clustered")), series,
            new XElement(C + "axId", new XAttribute("val", 1)), new XElement(C + "axId", new XAttribute("val", 2)));
        var text = new XElement(C + "tx", new XElement(C + "rich", new XElement(A + "bodyPr"), new XElement(A + "lstStyle"),
            new XElement(A + "p", new XElement(A + "r", new XElement(A + "t", title)))));
        return new XElement(C + "chartSpace", new XElement(C + "style", new XAttribute("val", 7)),
            new XElement(C + "chart", new XElement(C + "title", text),
                new XElement(C + "plotArea", new XElement(C + "layout"), column, Axis("catAx", 1, 2, "b"), Axis("valAx", 2, 1, "l"))));
    }
    private static XElement Axis(string name, int id, int other, string side) => new(C + name,
        new XElement(C + "axId", new XAttribute("val", id)),
        new XElement(C + "scaling", new XElement(C + "orientation", new XAttribute("val", "minMax"))),
        new XElement(C + "axPos", new XAttribute("val", side)), new XElement(C + "crossAx", new XAttribute("val", other)));
    private static XElement Cache(string name, params string[] values) => new(C + name,
        new XElement(C + "ptCount", new XAttribute("val", values.Length)), values.Select((value, index) => new XElement(C + "pt", new XAttribute("idx", index), new XElement(C + "v", value))));
    private static XElement Type(string path, string contentType) => new(Types + "Override", new XAttribute("PartName", "/" + path), new XAttribute("ContentType", contentType));
    private static XElement Relation(string id, string kind, string target) => new(Rel + "Relationship", new XAttribute("Id", id), new XAttribute("Type", OfficeRel + kind), new XAttribute("Target", target));
    private static void Add(ZipArchive archive, string path, XElement root) { using var stream = archive.CreateEntry(path).Open(); new XDocument(root).Save(stream); }
}
