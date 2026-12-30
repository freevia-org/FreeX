using System.IO;
using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

/// <summary>
/// Round-trip coverage for inline DrawingML charts (roadmap item W3): a <see cref="Run.Chart"/> must
/// survive write→read with its kind/title/categories/series values, materialise a real chart PART with a
/// content-type Override and a document relationship, and reference that part from an inline w:drawing.
/// </summary>
public class ChartRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";

    private const string ChartContentType = "application/vnd.openxmlformats-officedocument.drawingml.chart+xml";

    private static TextDocument RoundTrip(TextDocument document)
    {
        using var stream = new MemoryStream();
        DocxWriter.Write(document, stream);
        stream.Position = 0;
        return DocxReader.Read(stream);
    }

    private static byte[] WriteBytes(TextDocument document)
    {
        using var stream = new MemoryStream();
        DocxWriter.Write(document, stream);
        return stream.ToArray();
    }

    private static XDocument EntryXml(byte[] docx, string entryPath)
    {
        using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
        using var entry = zip.GetEntry(entryPath)!.Open();
        return XDocument.Load(entry);
    }

    private static byte[] ReplaceEntryXml(byte[] docx, string entryPath, XDocument replacement)
    {
        using var buffer = new MemoryStream();
        replacement.Save(buffer);
        return ReplaceEntryBytes(docx, entryPath, buffer.ToArray());
    }

    private static byte[] ReplaceEntryBytes(byte[] docx, string entryPath, byte[] replacement)
    {
        using var source = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
        using var output = new MemoryStream();
        using (var destination = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                var target = destination.CreateEntry(entry.FullName);
                using var targetStream = target.Open();
                if (entry.FullName == entryPath)
                {
                    targetStream.Write(replacement);
                }
                else
                {
                    using var sourceStream = entry.Open();
                    sourceStream.CopyTo(targetStream);
                }
            }
        }

        return output.ToArray();
    }

    private static byte[] AddEntryXml(byte[] package, string path, XDocument xml)
    {
        using var buffer = new MemoryStream();
        buffer.Write(package);
        buffer.Position = 0;
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        using (var stream = zip.CreateEntry(path).Open())
            xml.Save(stream);
        return buffer.ToArray();
    }

    private static TextDocument SingleColumnChartDocument()
    {
        var chart = Chart.Create(
            ChartKind.Column,
            categories: ["Q1", "Q2", "Q3"],
            values: [10.0, 25.5, 17.0],
            seriesName: "Revenue",
            title: "Quarterly Revenue");
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromChart(chart));
        doc.Blocks.Add(paragraph);
        return doc;
    }

    [Theory]
    [InlineData(ChartKind.Scatter)]
    [InlineData(ChartKind.Bubble)]
    public void ImportedChart_LiteralNumericCoordinatesAndSizesPreserveChartDetails(ChartKind kind)
    {
        var doc = new TextDocument();
        var chart = Chart.Create(kind, ["1", "2", "3"], [10, 20, 30], "Series", "Original");
        if (kind == ChartKind.Bubble)
            chart.Series[0].BubbleSizes.AddRange([4, 5, 6]);
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromChart(chart));
        doc.Blocks.Add(paragraph);
        const string path = "word/charts/chart1.xml";
        var original = WriteBytes(doc);
        var xml = EntryXml(original, path);
        xml.Descendants(C + "externalData").Remove();
        xml.Root!.AddFirst(new XComment("numeric source detail"));
        xml.Descendants(C + "ser").Single().Element(C + "tx")!.ReplaceNodes(new XElement(C + "v", "Series"));
        foreach (var source in xml.Descendants().Where(e => e.Name == C + "xVal" || e.Name == C + "yVal"
            || e.Name == C + "bubbleSize").ToArray())
        {
            var literal = new XElement(source.Descendants(C + "numCache").Single()) { Name = C + "numLit" };
            source.ReplaceNodes(literal);
        }
        using var input = new MemoryStream(ReplaceEntryXml(original, path, xml));
        var imported = DocxReader.Read(input);
        var edited = imported.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        edited.Categories[1] = "2.5";
        edited.Series[0].Values[0] = 11;
        edited.Series[0].Name = "Updated";
        edited.Title = "New title";
        if (kind == ChartKind.Bubble)
            edited.Series[0].BubbleSizes[2] = 9;
        var saved = WriteBytes(imported);
        EntryXml(saved, path).DescendantNodes().OfType<XComment>().Should().ContainSingle(c => c.Value == "numeric source detail");
        using var reopened = new MemoryStream(saved);
        var result = DocxReader.Read(reopened).Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        result.Categories.Should().Equal("1", "2.5", "3");
        result.Series[0].Values.Should().Equal(11, 20, 30);
        result.Series[0].Name.Should().Be("Updated");
        result.Title.Should().Be("New title");
        if (kind == ChartKind.Bubble)
            result.Series[0].BubbleSizes.Should().Equal(4, 5, 9);
    }

    [Fact]
    public void ImportedChart_LiteralValueEditsPreserveUnmodeledSeriesFormatting()
    {
        var original = WriteBytes(SingleColumnChartDocument());
        const string path = "word/charts/chart1.xml";
        var xml = EntryXml(original, path);
        xml.Descendants(C + "externalData").Remove();
        var reference = xml.Descendants(C + "val").Single().Element(C + "numRef")!;
        var literal = new XElement(reference.Element(C + "numCache")!);
        literal.Name = C + "numLit";
        reference.ReplaceWith(literal);
        var series = xml.Descendants(C + "ser").Single();
        series.Element(C + "spPr")?.Remove();
        series.Element(C + "cat")!.AddBeforeSelf(new XElement(C + "spPr", new XElement(A + "solidFill",
            new XElement(A + "srgbClr", new XAttribute("val", "123456")))));
        using var input = new MemoryStream(ReplaceEntryXml(original, path, xml));
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!;
        chart.Series[0].Values[1] = 99;

        var saved = WriteBytes(document);
        var written = EntryXml(saved, path);
        written.Descendants(C + "numLit").Single().Elements(C + "pt")
            .Select(point => point.Element(C + "v")!.Value).Should().Equal("10", "99", "17");
        written.Descendants(C + "ser").Single().Element(C + "spPr")!.Descendants(A + "srgbClr")
            .Single().Attribute("val")!.Value.Should().Be("123456");
        using var reopened = new MemoryStream(saved);
        DocxReader.Read(reopened).Paragraphs.Single().Runs.Single(run => run.Chart is not null)
            .Chart!.Series.Single().Values.Should().Equal(10, 99, 17);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImportedChart_LiteralLabelsAndNamesPreserveChartDetails(bool editTitles)
    {
        const string path = "word/charts/chart1.xml";
        var original = WriteBytes(SingleColumnChartDocument());
        var xml = EntryXml(original, path);
        xml.Descendants(C + "externalData").Remove();
        xml.Root!.AddFirst(new XComment("literal chart detail"));
        var category = xml.Descendants(C + "cat").Single();
        var literalCategory = new XElement(category.Descendants(C + "strCache").Single()) { Name = C + "strLit" };
        category.ReplaceNodes(literalCategory);
        var value = xml.Descendants(C + "val").Single();
        value.ReplaceNodes(new XElement(value.Descendants(C + "numCache").Single()) { Name = C + "numLit" });
        xml.Descendants(C + "ser").Single().Element(C + "tx")!.ReplaceNodes(new XElement(C + "v", "Revenue"));
        using var input = new MemoryStream(ReplaceEntryXml(original, path, xml));
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!;
        chart.Categories[1] = "Spring";
        chart.Series[0].Name = "Net revenue";
        chart.Series[0].Values[0] = 42;
        if (editTitles)
        {
            chart.Title = "Updated title";
            chart.CategoryAxisTitle = "Quarter";
            chart.ValueAxisTitle = "Revenue";
            chart.ShowLegend = true;
        }

        var saved = WriteBytes(document);
        var written = EntryXml(saved, path);
        written.DescendantNodes().OfType<XComment>().Should().ContainSingle(c => c.Value == "literal chart detail");
        written.Descendants(C + "strLit").Single().Elements(C + "pt").Select(p => p.Element(C + "v")!.Value)
            .Should().Equal("Q1", "Spring", "Q3");
        using var reopened = new MemoryStream(saved);
        var result = DocxReader.Read(reopened).Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!;
        result.Categories.Should().Equal("Q1", "Spring", "Q3");
        result.Series.Single().Name.Should().Be("Net revenue");
        result.Series.Single().Values.Should().Equal(42, 25.5, 17);
        if (editTitles)
        {
            result.Title.Should().Be("Updated title");
            result.CategoryAxisTitle.Should().Be("Quarter");
            result.ValueAxisTitle.Should().Be("Revenue");
            result.ShowLegend.Should().BeTrue();
        }
    }

    [Fact]
    public void ImportedMultiLevelChart_LabelEditsPreserveWorkbookAndChartDetails()
    {
        var source = SingleColumnChartDocument();
        var originalChart = source.Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!;
        originalChart.CategoryParentLevels.Add(["2024", null, "2025"]);
        var original = WriteBytes(source);
        const string chartPath = "word/charts/chart1.xml";
        string workbookPath;
        byte[] workbook;
        using (var zip = new ZipArchive(new MemoryStream(original), ZipArchiveMode.Read))
        {
            workbookPath = zip.Entries.Single(entry => entry.FullName.StartsWith("word/embeddings/", StringComparison.Ordinal)
                && entry.FullName.EndsWith(".xlsx", StringComparison.Ordinal)).FullName;
            using var stream = zip.GetEntry(workbookPath)!.Open();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            workbook = buffer.ToArray();
        }

        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var bookXml = EntryXml(workbook, "xl/workbook.xml");
        bookXml.Descendants(s + "sheet").Single().SetAttributeValue("name", "Sales Data");
        bookXml.Root!.Add(new XElement(s + "definedNames",
            new XElement(s + "definedName", new XAttribute("name", "KeepMe"), "'Sales Data'!$C$2")));
        workbook = ReplaceEntryXml(workbook, "xl/workbook.xml", bookXml);
        var chartXml = EntryXml(original, chartPath);
        chartXml.Root!.AddFirst(new XComment("original chart detail"));
        foreach (var formula in chartXml.Descendants(C + "f"))
            formula.Value = formula.Value.Replace("Sheet1!", "'Sales Data'!", StringComparison.Ordinal);
        original = ReplaceEntryBytes(ReplaceEntryXml(original, chartPath, chartXml), workbookPath, workbook);

        using var input = new MemoryStream(original);
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!;
        chart.Title = "Updated";
        chart.Categories[1] = "Spring";
        chart.CategoryParentLevels[0][0] = "FY 2024";
        chart.Series[0].Values[1] = 50;
        var saved = WriteBytes(document);
        var written = EntryXml(saved, chartPath);
        written.DescendantNodes().OfType<XComment>().Should().ContainSingle(c => c.Value == "original chart detail");
        written.Descendants(C + "multiLvlStrRef").Single().Element(C + "f")!.Value.Should().Contain("'Sales Data'!");
        using var savedZip = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        using var savedStream = savedZip.GetEntry(workbookPath)!.Open();
        using var savedBuffer = new MemoryStream();
        savedStream.CopyTo(savedBuffer);
        var savedBook = EntryXml(savedBuffer.ToArray(), "xl/workbook.xml");
        savedBook.Descendants(s + "definedName").Single().Attribute("name")!.Value.Should().Be("KeepMe");
        var sheet = EntryXml(savedBuffer.ToArray(), "xl/worksheets/sheet1.xml");
        string Cell(string address) => sheet.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == address).Value;
        Cell("A2").Should().Be("FY 2024");
        Cell("B3").Should().Be("Spring");
        Cell("C3").Should().Be("50");
        written.Descendants(C + "multiLvlStrCache").Remove();
        using var reopened = new MemoryStream(ReplaceEntryXml(saved, chartPath, written));
        var restored = DocxReader.Read(reopened).Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!;
        restored.Categories.Should().Equal("Q1", "Spring", "Q3");
        restored.CategoryParentLevels.Single().Should().Equal("FY 2024", null, "2025");
        restored.Series.Single().Values[1].Should().Be(50);
    }

    [Fact]
    public void ImportedMultiLevelChart_GroupBoundaryMovesPreserveWorkbook()
    {
        var source = SingleColumnChartDocument();
        source.Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!
            .CategoryParentLevels.Add(["2024", null, "2025"]);
        using var input = new MemoryStream(WriteBytes(source));
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!;
        chart.CategoryParentLevels[0][1] = "2025";
        chart.CategoryParentLevels[0][2] = null;
        var saved = WriteBytes(document);
        const string chartPath = "word/charts/chart1.xml";
        var xml = EntryXml(saved, chartPath);
        var parent = xml.Descendants(C + "multiLvlStrCache").Single().Elements(C + "lvl").Last();
        parent.Elements(C + "pt").Select(p => (string?)p.Attribute("idx")).Should().Equal("0", "1");
        using var zip = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        var entry = zip.Entries.Single(e => e.FullName.StartsWith("word/embeddings/", StringComparison.Ordinal)
            && e.FullName.EndsWith(".xlsx", StringComparison.Ordinal));
        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var sheet = EntryXml(buffer.ToArray(), "xl/worksheets/sheet1.xml");
        string? Cell(string address) => sheet.Descendants(s + "c")
            .SingleOrDefault(c => (string?)c.Attribute("r") == address)?.Value;
        Cell("A3").Should().Be("2025");
        Cell("A4").Should().BeNullOrEmpty();
        xml.Descendants(C + "multiLvlStrCache").Remove();
        using var reopened = new MemoryStream(ReplaceEntryXml(saved, chartPath, xml));
        DocxReader.Read(reopened).Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!
            .CategoryParentLevels.Single().Should().Equal("2024", "2025", null);
    }

    [Fact]
    public void ImportedChart_MultiLevelCategoriesSurviveEditsAndWorkbookRefresh()
    {
        var source = SingleColumnChartDocument();
        source.Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!.CategoryParentLevels
            .Add(["2024", null, "2025"]);
        var original = WriteBytes(source);
        using var input = new MemoryStream(original);
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!;
        chart.Categories.Should().Equal("Q1", "Q2", "Q3");
        chart.CategoryParentLevels.Single().Should().Equal("2024", null, "2025");
        var clone = chart.Clone();
        clone.CategoryParentLevels[0][0] = "changed";
        chart.CategoryParentLevels[0][0].Should().Be("2024");

        chart.Title = "Edited";
        var saved = WriteBytes(document);
        using var savedZip = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        var writtenPath = savedZip.Entries.Where(entry => entry.FullName.StartsWith("word/charts/chart", StringComparison.Ordinal)
                && entry.FullName.EndsWith(".xml", StringComparison.Ordinal))
            .Select(entry => entry.FullName)
            .Single(name => EntryXml(saved, name).Descendants(C + "val").Any(value =>
                value.Descendants(C + "f").Any(formula => formula.Value.Contains("$C$", StringComparison.Ordinal))));
        var written = EntryXml(saved, writtenPath);
        var relPath = "word/charts/_rels/" + Path.GetFileName(writtenPath) + ".rels";
        var target = EntryXml(saved, relPath).Root!.Elements().Single().Attribute("Target")!.Value;
        var writtenWorkbookPath = "word/" + target["../".Length..];
        using var workbookStream = savedZip.GetEntry(writtenWorkbookPath)!.Open();
        using var workbookBytes = new MemoryStream();
        workbookStream.CopyTo(workbookBytes);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var sheet = EntryXml(workbookBytes.ToArray(), "xl/worksheets/sheet1.xml");
        sheet.Descendants(s + "c").Select(cell => (string?)cell.Attribute("r")).Should().Contain(["A2", "B2", "C2"]);

        // The same hierarchy must also be recoverable when Word omitted the chart cache.
        written.Descendants(C + "multiLvlStrCache").Remove();
        using var uncached = new MemoryStream(ReplaceEntryXml(saved, writtenPath, written));
        var reopened = DocxReader.Read(uncached).Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!;
        reopened.Categories.Should().Equal("Q1", "Q2", "Q3");
        reopened.CategoryParentLevels.Single().Should().Equal("2024", null, "2025");
    }

    [Fact]
    public void ImportedChart_UncachedSingleCategoryRetainsItsParents()
    {
        var document = SingleColumnChartDocument();
        var chart = document.Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!;
        chart.Categories.Clear();
        chart.Categories.Add("Q1");
        chart.Series[0].Values.Clear();
        chart.Series[0].Values.Add(10);
        chart.CategoryParentLevels.Add(["2024"]);
        var bytes = WriteBytes(document);
        var path = "word/charts/chart1.xml";
        var xml = EntryXml(bytes, path);
        xml.Descendants(C + "multiLvlStrCache").Remove();
        using var input = new MemoryStream(ReplaceEntryXml(bytes, path, xml));
        var reopened = DocxReader.Read(input).Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!;
        reopened.Categories.Should().Equal("Q1");
        reopened.CategoryParentLevels.Single().Should().Equal("2024");
    }

    [Fact]
    public void ImportedChart_UncachedReferencesReadTheEmbeddedWorkbook()
    {
        var original = WriteBytes(SingleColumnChartDocument());
        using var zip = new ZipArchive(new MemoryStream(original), ZipArchiveMode.Read);
        var chartPath = zip.Entries.Single(entry => entry.FullName.StartsWith("word/charts/chart", StringComparison.Ordinal)
            && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)).FullName;
        var workbookPath = zip.Entries.Single(entry => entry.FullName.StartsWith("word/embeddings/", StringComparison.Ordinal)
            && entry.FullName.EndsWith(".xlsx", StringComparison.Ordinal)).FullName;
        using var workbookStream = zip.GetEntry(workbookPath)!.Open();
        using var workbookBytes = new MemoryStream();
        workbookStream.CopyTo(workbookBytes);
        var workbook = workbookBytes.ToArray();
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var workbookXml = EntryXml(workbook, "xl/workbook.xml");
        workbookXml.Descendants(s + "sheet").Single().SetAttributeValue("name", "Sales '24");
        workbookXml.Root!.Add(new XElement(s + "definedNames",
            new XElement(s + "definedName", new XAttribute("name", "CategoryLabels"), "'Sales ''24'!$A$2:$A$4")));
        workbook = ReplaceEntryXml(workbook, "xl/workbook.xml", workbookXml);
        var sheet = EntryXml(workbook, "xl/worksheets/sheet1.xml");
        var firstCategory = sheet.Descendants(s + "c").Single(cell => (string?)cell.Attribute("r") == "A2");
        firstCategory.SetAttributeValue("t", "s");
        firstCategory.ReplaceNodes(new XElement(s + "v", "0"));
        sheet.Descendants(s + "c").Single(cell => (string?)cell.Attribute("r") == "B2")
            .Element(s + "v")!.Value = "42";
        workbook = ReplaceEntryXml(workbook, "xl/worksheets/sheet1.xml", sheet);
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        var rels = EntryXml(workbook, "xl/_rels/workbook.xml.rels");
        rels.Root!.Add(new XElement(rel + "Relationship", new XAttribute("Id", "strings"),
            new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings"),
            new XAttribute("Target", "sharedStrings.xml")));
        workbook = ReplaceEntryXml(workbook, "xl/_rels/workbook.xml.rels", rels);
        workbook = AddEntryXml(workbook, "xl/sharedStrings.xml", new XDocument(new XElement(s + "sst",
            new XElement(s + "si", new XElement(s + "r", new XElement(s + "t", "Q")),
                new XElement(s + "r", new XElement(s + "t", "1"))))));
        var chartXml = EntryXml(original, chartPath);
        foreach (var formula in chartXml.Descendants(C + "f"))
            formula.Value = formula.Value.Replace("Sheet1!", "'Sales ''24'!", StringComparison.Ordinal);
        chartXml.Descendants(C + "cat").Single().Descendants(C + "f").Single().Value = "CategoryLabels";
        var cached = ReplaceEntryBytes(ReplaceEntryXml(original, chartPath, chartXml), workbookPath, workbook);
        using (var cachedInput = new MemoryStream(cached))
            DocxReader.Read(cachedInput).Paragraphs.Single().Runs.Single(run => run.Chart is not null)
                .Chart!.Series.Single().Values[0].Should().Be(10);
        chartXml.Descendants(C + "strCache").Remove();
        chartXml.Descendants(C + "numCache").Remove();
        var modified = ReplaceEntryBytes(ReplaceEntryXml(original, chartPath, chartXml), workbookPath, workbook);
        using var input = new MemoryStream(modified);
        var chart = DocxReader.Read(input).Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!;
        chart.Categories.Should().Equal("Q1", "Q2", "Q3");
        chart.Series.Single().Name.Should().Be("Revenue");
        chart.Series.Single().Values.Should().Equal(42, 25.5, 17);
    }

    [Theory]
    [InlineData("external")]
    [InlineData("invalidWorkbook")]
    [InlineData("externalFormula")]
    [InlineData("oversizedRange")]
    public void ImportedChart_UnresolvableWorkbookReferencesDoNotEscapeOrAllocate(string failure)
    {
        var original = WriteBytes(SingleColumnChartDocument());
        using var zip = new ZipArchive(new MemoryStream(original), ZipArchiveMode.Read);
        var chartPath = zip.Entries.Single(entry => entry.FullName.StartsWith("word/charts/chart", StringComparison.Ordinal)
            && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)).FullName;
        var workbookPath = zip.Entries.Single(entry => entry.FullName.StartsWith("word/embeddings/", StringComparison.Ordinal)
            && entry.FullName.EndsWith(".xlsx", StringComparison.Ordinal)).FullName;
        var chartXml = EntryXml(original, chartPath);
        chartXml.Descendants(C + "strCache").Remove();
        chartXml.Descendants(C + "numCache").Remove();
        if (failure is "externalFormula" or "oversizedRange")
            foreach (var formula in chartXml.Descendants(C + "f"))
                formula.Value = failure == "externalFormula" ? "'[other.xlsx]Sheet1'!A1:A4" : "Sheet1!A1:A1048576";
        var modified = ReplaceEntryXml(original, chartPath, chartXml);
        if (failure == "invalidWorkbook")
            modified = ReplaceEntryBytes(modified, workbookPath, [1, 2, 3]);
        if (failure == "external")
        {
            var slash = chartPath.LastIndexOf('/');
            var relPath = chartPath[..slash] + "/_rels/" + chartPath[(slash + 1)..] + ".rels";
            var rels = EntryXml(modified, relPath);
            rels.Root!.Elements().Single().SetAttributeValue("TargetMode", "External");
            modified = ReplaceEntryXml(modified, relPath, rels);
        }
        using var input = new MemoryStream(modified);
        var chart = DocxReader.Read(input).Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!;
        chart.Categories.Should().BeEmpty();
        chart.Series.Single().Values.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void ImportedChart_LiteralAndCachedPointsRetainTheirIndices(bool literal, bool numericCategories)
    {
        var original = WriteBytes(SingleColumnChartDocument());
        using var zip = new ZipArchive(new MemoryStream(original), ZipArchiveMode.Read);
        var path = zip.Entries.Single(entry => entry.FullName.StartsWith("word/charts/chart", StringComparison.Ordinal)
            && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)).FullName;
        var xml = EntryXml(original, path);
        var series = xml.Descendants(C + "ser").Single();
        XElement Point(int index, string value) =>
            new(C + "pt", new XAttribute("idx", index), new XElement(C + "v", value));
        XElement Data(string type, params XElement[] points)
        {
            var data = new XElement(C + (literal ? type + "Lit" : type + "Cache"),
                new XElement(C + "ptCount", new XAttribute("val", 4)), points);
            return literal ? data : new XElement(C + (type + "Ref"), new XElement(C + "f", "Sheet1!A1:A4"), data);
        }

        series.Element(C + "tx")!.ReplaceNodes(new XElement(C + "v", "Imported"));
        series.Element(C + "cat")!.ReplaceNodes(numericCategories
            ? Data("num", Point(2, "3"), Point(0, "1"))
            : Data("str", Point(2, "C"), Point(0, "A")));
        series.Element(C + "val")!.ReplaceNodes(Data("num", Point(2, "30"), Point(0, "10")));
        using var input = new MemoryStream(ReplaceEntryXml(original, path, xml));
        var imported = DocxReader.Read(input);
        var chart = imported.Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!;
        chart.Series.Single().Name.Should().Be("Imported");
        var expectedCategories = numericCategories ? new[] { "1", "0", "3", "0" } : ["A", "", "C", ""];
        chart.Categories.Should().Equal(expectedCategories);
        chart.Series.Single().Values.Should().Equal(10, 0, 30, 0);

        chart.Title = "Edited";
        var reopened = RoundTrip(imported).Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!;
        reopened.Categories.Should().Equal(expectedCategories);
        reopened.Series.Single().Values.Should().Equal(10, 0, 30, 0);
    }

    [Fact]
    public void ImportedChart_LegendTogglePreservesWorkbookAndOtherChartDetails()
    {
        var source = SingleColumnChartDocument();
        source.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!.ShowLegend = true;
        var original = WriteBytes(source);
        const string chartPath = "word/charts/chart1.xml";
        var xml = EntryXml(original, chartPath);
        xml.Root!.AddFirst(new XComment("legend source detail"));
        xml.Descendants(C + "legendPos").Single().SetAttributeValue("val", "r");
        original = ReplaceEntryXml(original, chartPath, xml);
        using var input = new MemoryStream(original);
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;

        chart.Title = "New title";
        var titled = WriteBytes(document);
        EntryXml(titled, chartPath).Descendants(C + "legendPos").Single().Attribute("val")!.Value.Should().Be("r");
        chart.ShowLegend = false;
        var hidden = WriteBytes(document);
        EntryXml(hidden, chartPath).Descendants(C + "legend").Should().BeEmpty();
        EntryXml(hidden, chartPath).DescendantNodes().OfType<XComment>()
            .Should().ContainSingle(c => c.Value == "legend source detail");

        chart.ShowLegend = true;
        chart.Series[0].Values[0] = 123;
        var combined = WriteBytes(document);
        EntryXml(combined, chartPath).DescendantNodes().OfType<XComment>()
            .Should().ContainSingle(c => c.Value == "legend source detail");
        using var reread = new MemoryStream(combined);
        var reopened = DocxReader.Read(reread).Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        reopened.ShowLegend.Should().BeTrue();
        reopened.Series[0].Values[0].Should().Be(123);
    }

    [Fact]
    public void ImportedChart_AxisTitleEditsPreserveOriginalPackage()
    {
        var source = SingleColumnChartDocument();
        var initial = source.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        initial.Title = "Chart title";
        initial.CategoryAxisTitle = "Old category";
        initial.ValueAxisTitle = "Old value";
        var original = WriteBytes(source);
        const string chartPath = "word/charts/chart1.xml";
        var xml = EntryXml(original, chartPath);
        xml.Root!.AddFirst(new XComment("axis source detail"));
        xml.Descendants(C + "catAx").Single().Element(C + "title")!.Add(new XElement(C + "layout"));
        original = ReplaceEntryXml(original, chartPath, xml);
        using var input = new MemoryStream(original);
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        chart.CategoryAxisTitle = "New category";
        chart.ValueAxisTitle = null;
        var saved = WriteBytes(document);
        var savedXml = EntryXml(saved, chartPath);
        savedXml.DescendantNodes().OfType<XComment>().Should().ContainSingle(c => c.Value == "axis source detail");
        savedXml.Descendants(C + "catAx").Single().Element(C + "title")!.Element(C + "layout").Should().NotBeNull();
        using var reread = new MemoryStream(saved);
        var reopened = DocxReader.Read(reread).Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        reopened.Title.Should().Be("Chart title");
        reopened.CategoryAxisTitle.Should().Be("New category");
        reopened.ValueAxisTitle.Should().BeNull();

        chart.ValueAxisTitle = "Restored value";
        chart.Series[0].Values[0] = 123;
        var combinedBytes = WriteBytes(document);
        EntryXml(combinedBytes, chartPath).DescendantNodes().OfType<XComment>()
            .Should().ContainSingle(c => c.Value == "axis source detail");
        using var combined = new MemoryStream(combinedBytes);
        var combinedChart = DocxReader.Read(combined).Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        combinedChart.ValueAxisTitle.Should().Be("Restored value");
        combinedChart.Series[0].Values[0].Should().Be(123);
    }

    [Fact]
    public void ImportedChart_TitleEditsPreserveOriginalWorkbookAndChartDetails()
    {
        var source = SingleColumnChartDocument();
        source.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!.Title = "Original";
        var original = WriteBytes(source);
        const string chartPath = "word/charts/chart1.xml";
        var xml = EntryXml(original, chartPath);
        xml.Root!.AddFirst(new XComment("source-only chart detail"));
        original = ReplaceEntryXml(original, chartPath, xml);
        using var input = new MemoryStream(original);
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;

        byte[] Workbook(byte[] package)
        {
            using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
            using var entry = zip.Entries.Single(e => e.FullName.StartsWith("word/embeddings/", StringComparison.Ordinal)
                && e.FullName.EndsWith(".xlsx", StringComparison.Ordinal)).Open();
            using var buffer = new MemoryStream();
            entry.CopyTo(buffer);
            return buffer.ToArray();
        }

        foreach (var title in new string?[] { "Updated", null, "Restored" })
        {
            chart.Title = title;
            chart.WidthPt += 10;
            var saved = WriteBytes(document);
            var savedXml = EntryXml(saved, chartPath);
            savedXml.DescendantNodes().OfType<XComment>().Should().ContainSingle(c => c.Value == "source-only chart detail");
            Workbook(saved).Should().Equal(Workbook(original));
            using var reread = new MemoryStream(saved);
            var reopened = DocxReader.Read(reread).Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
            reopened.Title.Should().Be(title);
            reopened.WidthPt.Should().BeApproximately(chart.WidthPt, 0.01);
        }

        chart.Title = "Data and title";
        chart.Series[0].Values[0] = 123;
        var combined = WriteBytes(document);
        EntryXml(combined, chartPath).DescendantNodes().OfType<XComment>()
            .Should().ContainSingle(c => c.Value == "source-only chart detail");
        Workbook(combined).Should().NotEqual(Workbook(original));
        using var combinedInput = new MemoryStream(combined);
        var combinedChart = DocxReader.Read(combinedInput).Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        combinedChart.Title.Should().Be("Data and title");
        combinedChart.Series[0].Values[0].Should().Be(123);
    }

    [Fact]
    public void ImportedChart_ValueEditPreservesWorkbookAndUnrelatedFormula()
    {
        var original = WriteBytes(SingleColumnChartDocument());
        using var package = new ZipArchive(new MemoryStream(original), ZipArchiveMode.Read);
        var chartPath = package.Entries.Single(e => e.FullName.StartsWith("word/charts/chart", StringComparison.Ordinal)
            && e.FullName.EndsWith(".xml", StringComparison.Ordinal)).FullName;
        var workbookPath = package.Entries.Single(e => e.FullName.StartsWith("word/embeddings/", StringComparison.Ordinal)
            && e.FullName.EndsWith(".xlsx", StringComparison.Ordinal)).FullName;
        using var workbookEntry = package.GetEntry(workbookPath)!.Open();
        using var workbookBuffer = new MemoryStream();
        workbookEntry.CopyTo(workbookBuffer);
        var workbook = workbookBuffer.ToArray();
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string sheetPath = "xl/worksheets/sheet1.xml";
        var sheet = EntryXml(workbook, sheetPath);
        sheet.Descendants(s + "row").Single(row => (string?)row.Attribute("r") == "2")
            .Add(new XElement(s + "c", new XAttribute("r", "Z2"),
                new XElement(s + "f", "SUM(B2:B3)"), new XElement(s + "v", "42")));
        workbook = ReplaceEntryXml(workbook, sheetPath, sheet);
        var workbookRels = EntryXml(workbook, "xl/_rels/workbook.xml.rels");
        workbookRels.Root!.Add(new XElement(Rel + "Relationship", new XAttribute("Id", "rIdCalc"),
            new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/calcChain"),
            new XAttribute("Target", "calcChain.xml")));
        workbook = ReplaceEntryXml(workbook, "xl/_rels/workbook.xml.rels", workbookRels);
        var workbookTypes = EntryXml(workbook, "[Content_Types].xml");
        workbookTypes.Root!.Add(new XElement(Ct + "Override", new XAttribute("PartName", "/xl/calcChain.xml"),
            new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.calcChain+xml")));
        workbook = ReplaceEntryXml(workbook, "[Content_Types].xml", workbookTypes);
        using (var buffer = new MemoryStream())
        {
            buffer.Write(workbook);
            buffer.Position = 0;
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
            using (var stream = zip.CreateEntry("xl/calcChain.xml").Open())
                new XDocument(new XElement(s + "calcChain")).Save(stream);
            workbook = buffer.ToArray();
        }
        original = ReplaceEntryBytes(original, workbookPath, workbook);
        var chartXml = EntryXml(original, chartPath);
        chartXml.Root!.AddFirst(new XComment("source-only detail"));
        original = ReplaceEntryXml(original, chartPath, chartXml);
        using var input = new MemoryStream(original);
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        chart.Series[0].Values[0] = 123;

        var saved = WriteBytes(document);
        EntryXml(saved, chartPath).DescendantNodes().OfType<XComment>()
            .Should().ContainSingle(c => c.Value == "source-only detail");
        using var savedPackage = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        using var savedWorkbook = savedPackage.GetEntry(workbookPath)!.Open();
        using var savedBuffer = new MemoryStream();
        savedWorkbook.CopyTo(savedBuffer);
        var savedSheet = EntryXml(savedBuffer.ToArray(), sheetPath);
        EntryXml(savedBuffer.ToArray(), "xl/workbook.xml").Root!.Element(s + "calcPr")!
            .Attribute("fullCalcOnLoad")!.Value.Should().Be("1");
        using var updatedWorkbook = new ZipArchive(new MemoryStream(savedBuffer.ToArray()), ZipArchiveMode.Read);
        updatedWorkbook.GetEntry("xl/calcChain.xml").Should().BeNull();
        EntryXml(savedBuffer.ToArray(), "xl/_rels/workbook.xml.rels").Root!.Elements(Rel + "Relationship")
            .Should().NotContain(e => (string?)e.Attribute("Id") == "rIdCalc");
        EntryXml(savedBuffer.ToArray(), "[Content_Types].xml").Root!.Elements(Ct + "Override")
            .Should().NotContain(e => (string?)e.Attribute("PartName") == "/xl/calcChain.xml");
        savedSheet.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "Z2")
            .Element(s + "f")!.Value.Should().Be("SUM(B2:B3)");
        savedSheet.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "B2")
            .Element(s + "v")!.Value.Should().Be("123");
        using var reread = new MemoryStream(saved);
        DocxReader.Read(reread).Paragraphs.Single().Runs.Single(r => r.Chart is not null)
            .Chart!.Series[0].Values[0].Should().Be(123);
    }

    [Fact]
    public void ImportedChart_LabelAndValueEditsUpdateTheOriginalWorkbook()
    {
        var original = WriteBytes(SingleColumnChartDocument());
        using var package = new ZipArchive(new MemoryStream(original), ZipArchiveMode.Read);
        var chartPath = package.Entries.Single(e => e.FullName.StartsWith("word/charts/chart", StringComparison.Ordinal)
            && e.FullName.EndsWith(".xml", StringComparison.Ordinal)).FullName;
        var workbookPath = package.Entries.Single(e => e.FullName.StartsWith("word/embeddings/", StringComparison.Ordinal)
            && e.FullName.EndsWith(".xlsx", StringComparison.Ordinal)).FullName;
        var chartXml = EntryXml(original, chartPath);
        chartXml.Root!.AddFirst(new XComment("source-only detail"));
        original = ReplaceEntryXml(original, chartPath, chartXml);
        using var input = new MemoryStream(original);
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        chart.Categories[0] = "New category";
        chart.Series[0].Name = "New series";
        chart.Series[0].Values[0] = 123;
        var saved = WriteBytes(document);
        EntryXml(saved, chartPath).DescendantNodes().OfType<XComment>()
            .Should().ContainSingle(c => c.Value == "source-only detail");
        using var savedPackage = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        using var entry = savedPackage.GetEntry(workbookPath)!.Open();
        using var buffer = new MemoryStream();
        entry.CopyTo(buffer);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var sheet = EntryXml(buffer.ToArray(), "xl/worksheets/sheet1.xml");
        string CellText(string address) => sheet.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == address)
            .Descendants(s + "t").Single().Value;
        CellText("A2").Should().Be("New category");
        CellText("B1").Should().Be("New series");
        using var reread = new MemoryStream(saved);
        var reopened = DocxReader.Read(reread).Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        reopened.Categories[0].Should().Be("New category");
        reopened.Series[0].Name.Should().Be("New series");
        reopened.Series[0].Values[0].Should().Be(123);
    }

    [Theory]
    [InlineData(ChartKind.Scatter)]
    [InlineData(ChartKind.Bubble)]
    public void ImportedChart_XAndSeriesNameEditsPreserveWorkbook(ChartKind kind)
    {
        var source = SingleColumnChartDocument();
        var paragraph = source.Paragraphs.Single();
        paragraph.Runs.Clear();
        paragraph.Runs.Add(Run.FromChart(Chart.Create(kind, ["1", "2", "3"], [10, 20, 30], seriesName: "Series")));
        var original = WriteBytes(source);
        using var package = new ZipArchive(new MemoryStream(original), ZipArchiveMode.Read);
        var chartPath = package.Entries.Single(e => e.FullName.StartsWith("word/charts/chart", StringComparison.Ordinal)
            && e.FullName.EndsWith(".xml", StringComparison.Ordinal)).FullName;
        var workbookPath = package.Entries.Single(e => e.FullName.StartsWith("word/embeddings/", StringComparison.Ordinal)
            && e.FullName.EndsWith(".xlsx", StringComparison.Ordinal)).FullName;
        var chartXml = EntryXml(original, chartPath);
        chartXml.Root!.AddFirst(new XComment("source-only detail"));
        original = ReplaceEntryXml(original, chartPath, chartXml);
        using var input = new MemoryStream(original);
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        chart.Categories[0] = "1.5";
        chart.Series[0].Name = "New series";
        chart.Series[0].Values[0] = 123;
        var saved = WriteBytes(document);
        EntryXml(saved, chartPath).DescendantNodes().OfType<XComment>()
            .Should().ContainSingle(c => c.Value == "source-only detail");
        using var savedPackage = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        using var entry = savedPackage.GetEntry(workbookPath)!.Open();
        using var buffer = new MemoryStream();
        entry.CopyTo(buffer);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var sheet = EntryXml(buffer.ToArray(), "xl/worksheets/sheet1.xml");
        sheet.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "A2")
            .Element(s + "v")!.Value.Should().Be("1.5");
        sheet.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "B1")
            .Descendants(s + "t").Single().Value.Should().Be("New series");
        using var reread = new MemoryStream(saved);
        var reopened = DocxReader.Read(reread).Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        reopened.Categories[0].Should().Be("1.5");
        reopened.Series[0].Values[0].Should().Be(123);
    }

    [Fact]
    public void ImportedBubbleChart_SizeEditPreservesWorkbook()
    {
        var source = SingleColumnChartDocument();
        var paragraph = source.Paragraphs.Single();
        paragraph.Runs.Clear();
        var bubble = Chart.Create(ChartKind.Bubble, ["1", "2", "3"], [10, 20, 30], seriesName: "Series");
        bubble.Series[0].BubbleSizes.AddRange([4, 5, 6]);
        paragraph.Runs.Add(Run.FromChart(bubble));
        var original = WriteBytes(source);
        using var package = new ZipArchive(new MemoryStream(original), ZipArchiveMode.Read);
        var chartPath = package.Entries.Single(e => e.FullName.StartsWith("word/charts/chart", StringComparison.Ordinal)
            && e.FullName.EndsWith(".xml", StringComparison.Ordinal)).FullName;
        var workbookPath = package.Entries.Single(e => e.FullName.StartsWith("word/embeddings/", StringComparison.Ordinal)
            && e.FullName.EndsWith(".xlsx", StringComparison.Ordinal)).FullName;
        var chartXml = EntryXml(original, chartPath);
        chartXml.Root!.AddFirst(new XComment("source-only detail"));
        original = ReplaceEntryXml(original, chartPath, chartXml);
        using var input = new MemoryStream(original);
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        chart.Series[0].BubbleSizes[0] = 9;
        var saved = WriteBytes(document);
        EntryXml(saved, chartPath).DescendantNodes().OfType<XComment>()
            .Should().ContainSingle(c => c.Value == "source-only detail");
        using var savedPackage = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        using var entry = savedPackage.GetEntry(workbookPath)!.Open();
        using var buffer = new MemoryStream();
        entry.CopyTo(buffer);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        EntryXml(buffer.ToArray(), "xl/worksheets/sheet1.xml").Descendants(s + "c")
            .Single(c => (string?)c.Attribute("r") == "C2").Element(s + "v")!.Value.Should().Be("9");
        using var reread = new MemoryStream(saved);
        DocxReader.Read(reread).Paragraphs.Single().Runs.Single(r => r.Chart is not null)
            .Chart!.Series[0].BubbleSizes[0].Should().Be(9);
    }

    [Fact]
    public void ImportedChart_NumericCategoryEditPreservesWorkbook()
    {
        var source = SingleColumnChartDocument();
        var originalChart = source.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        originalChart.Categories.Clear();
        originalChart.Categories.AddRange(["1", "2", "3"]);
        var original = WriteBytes(source);
        using var package = new ZipArchive(new MemoryStream(original), ZipArchiveMode.Read);
        var chartPath = package.Entries.Single(e => e.FullName.StartsWith("word/charts/chart", StringComparison.Ordinal)
            && e.FullName.EndsWith(".xml", StringComparison.Ordinal)).FullName;
        var workbookPath = package.Entries.Single(e => e.FullName.StartsWith("word/embeddings/", StringComparison.Ordinal)
            && e.FullName.EndsWith(".xlsx", StringComparison.Ordinal)).FullName;
        var chartXml = EntryXml(original, chartPath);
        var reference = chartXml.Descendants(C + "cat").Single().Element(C + "strRef")!;
        reference.Name = C + "numRef";
        var cache = reference.Element(C + "strCache")!;
        cache.Name = C + "numCache";
        cache.AddFirst(new XElement(C + "formatCode", "General"));
        chartXml.Root!.AddFirst(new XComment("source-only detail"));
        original = ReplaceEntryXml(original, chartPath, chartXml);
        using var workbookEntry = package.GetEntry(workbookPath)!.Open();
        using var workbookBuffer = new MemoryStream();
        workbookEntry.CopyTo(workbookBuffer);
        var workbook = workbookBuffer.ToArray();
        const string sheetPath = "xl/worksheets/sheet1.xml";
        var sheet = EntryXml(workbook, sheetPath);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        foreach (var cell in sheet.Descendants(s + "c").Where(c => ((string?)c.Attribute("r")) is "A2" or "A3" or "A4"))
        {
            var value = cell.Descendants(s + "t").Single().Value;
            cell.Attribute("t")?.Remove();
            cell.Elements().Remove();
            cell.Add(new XElement(s + "v", value));
        }
        workbook = ReplaceEntryXml(workbook, sheetPath, sheet);
        original = ReplaceEntryBytes(original, workbookPath, workbook);
        using var input = new MemoryStream(original);
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        chart.Categories[0] = "1.5";
        var saved = WriteBytes(document);
        EntryXml(saved, chartPath).DescendantNodes().OfType<XComment>()
            .Should().ContainSingle(c => c.Value == "source-only detail");
        using var savedPackage = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        using var entry = savedPackage.GetEntry(workbookPath)!.Open();
        using var buffer = new MemoryStream();
        entry.CopyTo(buffer);
        EntryXml(buffer.ToArray(), sheetPath).Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "A2")
            .Element(s + "v")!.Value.Should().Be("1.5");
        using var reread = new MemoryStream(saved);
        DocxReader.Read(reread).Paragraphs.Single().Runs.Single(r => r.Chart is not null)
            .Chart!.Categories[0].Should().Be("1.5");
    }

    [Fact]
    public void ImportedChart_ShrinkPreservesWorkbookAndShortensReferences()
    {
        var original = WriteBytes(SingleColumnChartDocument());
        using var package = new ZipArchive(new MemoryStream(original), ZipArchiveMode.Read);
        var chartPath = package.Entries.Single(e => e.FullName.StartsWith("word/charts/chart", StringComparison.Ordinal)
            && e.FullName.EndsWith(".xml", StringComparison.Ordinal)).FullName;
        var workbookPath = package.Entries.Single(e => e.FullName.StartsWith("word/embeddings/", StringComparison.Ordinal)
            && e.FullName.EndsWith(".xlsx", StringComparison.Ordinal)).FullName;
        var xml = EntryXml(original, chartPath);
        xml.Root!.AddFirst(new XComment("keep chart details"));
        original = ReplaceEntryXml(original, chartPath, xml);
        using var input = new MemoryStream(original);
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        chart.Categories.RemoveAt(chart.Categories.Count - 1);
        chart.Series[0].Values.RemoveAt(chart.Series[0].Values.Count - 1);
        var saved = WriteBytes(document);
        var savedXml = EntryXml(saved, chartPath);
        savedXml.DescendantNodes().OfType<XComment>().Should().ContainSingle(c => c.Value == "keep chart details");
        savedXml.Descendants(C + "val").Single().Descendants(C + "f").Single().Value.Should().Be("Sheet1!$B$2:$B$3");
        using var savedPackage = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        using var before = package.GetEntry(workbookPath)!.Open();
        using var after = savedPackage.GetEntry(workbookPath)!.Open();
        using var beforeBytes = new MemoryStream();
        using var afterBytes = new MemoryStream();
        before.CopyTo(beforeBytes);
        after.CopyTo(afterBytes);
        afterBytes.ToArray().Should().Equal(beforeBytes.ToArray());
        using var reopened = new MemoryStream(saved);
        DocxReader.Read(reopened).Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!
            .Categories.Should().Equal("Q1", "Q2");
    }

    [Fact]
    public void ImportedChart_GrowthPreservesUnrelatedWorkbookCells()
    {
        var original = WriteBytes(SingleColumnChartDocument());
        using var package = new ZipArchive(new MemoryStream(original), ZipArchiveMode.Read);
        var workbookPath = package.Entries.Single(e => e.FullName.StartsWith("word/embeddings/", StringComparison.Ordinal)
            && e.FullName.EndsWith(".xlsx", StringComparison.Ordinal)).FullName;
        using var workbookEntry = package.GetEntry(workbookPath)!.Open();
        using var buffer = new MemoryStream();
        workbookEntry.CopyTo(buffer);
        var workbook = buffer.ToArray();
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string sheetPath = "xl/worksheets/sheet1.xml";
        var sheet = EntryXml(workbook, sheetPath);
        sheet.Descendants(s + "row").Single(row => (string?)row.Attribute("r") == "2")
            .Add(new XElement(s + "c", new XAttribute("r", "Z2"),
                new XElement(s + "f", "SUM(B2:B3)"), new XElement(s + "v", "42")));
        workbook = ReplaceEntryXml(workbook, sheetPath, sheet);
        original = ReplaceEntryBytes(original, workbookPath, workbook);
        using var input = new MemoryStream(original);
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        chart.Categories.Add("Q4");
        chart.Series[0].Values.Add(456);
        var saved = WriteBytes(document);
        using var savedPackage = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        using var savedEntry = savedPackage.GetEntry(workbookPath)!.Open();
        using var savedBuffer = new MemoryStream();
        savedEntry.CopyTo(savedBuffer);
        var savedSheet = EntryXml(savedBuffer.ToArray(), sheetPath);
        savedSheet.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "Z2")
            .Element(s + "f")!.Value.Should().Be("SUM(B2:B3)");
        savedSheet.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "B5")
            .Element(s + "v")!.Value.Should().Be("456");
        using var reopened = new MemoryStream(saved);
        DocxReader.Read(reopened).Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!
            .Categories.Should().Equal("Q1", "Q2", "Q3", "Q4");
    }

    [Fact]
    public void ImportedChart_ResizePreservesChartDetailsAndEditableWorkbook()
    {
        const string chartPath = "word/charts/chart1.xml";
        var original = WriteBytes(SingleColumnChartDocument());
        var xml = EntryXml(original, chartPath);
        xml.Root!.AddFirst(new XComment("source chart detail"));
        using var input = new MemoryStream(ReplaceEntryXml(original, chartPath, xml));
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        chart.Categories.Add("Q4");
        chart.Series[0].Values.Add(456);

        var saved = WriteBytes(document);
        var savedChart = EntryXml(saved, chartPath);
        savedChart.DescendantNodes().OfType<XComment>().Should().ContainSingle(c => c.Value == "source chart detail");
        savedChart.Descendants(C + "val").Single().Descendants(C + "f").Single().Value.Should().Be("Sheet1!$B$2:$B$5");
        using var package = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        var embedding = package.Entries.Single(e => e.FullName.StartsWith("word/embeddings/", StringComparison.Ordinal));
        using var workbookBytes = new MemoryStream();
        using (var stream = embedding.Open())
            stream.CopyTo(workbookBytes);
        workbookBytes.Position = 0;
        using var workbook = new ZipArchive(workbookBytes, ZipArchiveMode.Read);
        using var sheetStream = workbook.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var sheet = XDocument.Load(sheetStream);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        sheet.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "B5")
            .Element(s + "v")!.Value.Should().Be("456");
        using var reopened = new MemoryStream(saved);
        var result = DocxReader.Read(reopened).Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        result.Categories.Should().Equal("Q1", "Q2", "Q3", "Q4");
        result.Series[0].Values.Should().Equal(10, 25.5, 17, 456);
    }

    [Fact]
    public void ImportedChart_ChangedSeriesLengthUsesRegeneratedData()
    {
        var original = WriteBytes(SingleColumnChartDocument());
        using var input = new MemoryStream(original);
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        chart.Series[0].Values.Add(456);
        using var saved = new MemoryStream(WriteBytes(document));
        var reopened = DocxReader.Read(saved).Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        reopened.Series[0].Values.Should().EndWith(456);
    }

    [Fact]
    public void ImportedChart_UnchangedPreservesSourceParts_AndEditsStillWriteNewData()
    {
        var original = WriteBytes(SingleColumnChartDocument());
        using var originalZip = new ZipArchive(new MemoryStream(original), ZipArchiveMode.Read);
        var chartPath = originalZip.Entries.Single(e => e.FullName.StartsWith("word/charts/chart", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)).FullName;
        var workbookPath = originalZip.Entries.Single(e => e.FullName.StartsWith("word/embeddings/", StringComparison.Ordinal) && e.FullName.EndsWith(".xlsx", StringComparison.Ordinal)).FullName;
        var chartXml = EntryXml(original, chartPath);
        chartXml.Root!.AddFirst(new XComment("source-only chart detail"));
        var importedBytes = ReplaceEntryXml(original, chartPath, chartXml);
        using var input = new MemoryStream(importedBytes);
        var imported = DocxReader.Read(input);
        var chart = imported.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        chart.Source.Should().NotBeNull();

        var saved = WriteBytes(imported);
        EntryXml(saved, chartPath).DescendantNodes().OfType<XComment>()
            .Should().ContainSingle(c => c.Value == "source-only chart detail");
        using var savedZip = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        using var originalWorkbook = originalZip.GetEntry(workbookPath)!.Open();
        using var savedWorkbook = savedZip.GetEntry(workbookPath)!.Open();
        using var originalData = new MemoryStream();
        using var savedData = new MemoryStream();
        originalWorkbook.CopyTo(originalData);
        savedWorkbook.CopyTo(savedData);
        savedData.ToArray().Should().Equal(originalData.ToArray());

        chart.Title = "Edited title";
        chart.Series[0].Values[0] = 123;
        using var edited = new MemoryStream(WriteBytes(imported));
        var reopened = DocxReader.Read(edited).Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        reopened.Title.Should().Be("Edited title");
        reopened.Series[0].Values[0].Should().Be(123);
    }

    [Fact]
    public void ImportedCharts_MergedWithConflictingPartNames_RemainEditableAndPreserved()
    {
        using var firstStream = new MemoryStream(WriteBytes(SingleColumnChartDocument()));
        var secondBytes = WriteBytes(SingleColumnChartDocument());
        using var package = new ZipArchive(new MemoryStream(secondBytes), ZipArchiveMode.Read);
        var chartPath = package.Entries.Single(e => e.FullName.StartsWith("word/charts/chart", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)).FullName;
        var secondXml = EntryXml(secondBytes, chartPath);
        secondXml.Root!.AddFirst(new XComment("different source chart"));
        using var secondStream = new MemoryStream(ReplaceEntryXml(secondBytes, chartPath, secondXml));
        var target = DocxReader.Read(firstStream);
        var source = DocxReader.Read(secondStream);
        var blocks = DocumentMerge.CloneBlocksForInsertion(target, source);
        DocumentMerge.InsertBlocksAt(target, target.Blocks.Count, blocks);

        using var merged = new MemoryStream(WriteBytes(target));
        var reopened = DocxReader.Read(merged);
        var charts = reopened.Paragraphs.SelectMany(p => p.Runs).Where(r => r.Chart is not null)
            .Select(r => r.Chart!).ToList();
        charts.Should().HaveCount(2);
        charts.Should().OnlyContain(c => c.Source != null);
        charts.Select(c => c.Source!.Drawing.References[0].PreservedPartName)
            .Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void ColumnChart_KindTitleCategoriesAndValues_SurviveRoundTrip()
    {
        var read = RoundTrip(SingleColumnChartDocument());

        var chartRun = read.Paragraphs.Single().Runs.Single(r => r.Chart is not null);
        var chart = chartRun.Chart!;

        chart.Kind.Should().Be(ChartKind.Column);
        chart.Title.Should().Be("Quarterly Revenue");
        chart.Categories.Should().Equal("Q1", "Q2", "Q3");

        var series = chart.Series.Should().ContainSingle().Subject;
        series.Name.Should().Be("Revenue");
        series.Values.Should().Equal(10.0, 25.5, 17.0);
    }

    [Fact]
    public void Chart_PartContentTypeOverrideAndRelationship_ArePresentInZip()
    {
        var docx = WriteBytes(SingleColumnChartDocument());

        // The chart part itself exists in the package.
        using (var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read))
        {
            zip.GetEntry("word/charts/chart1.xml").Should().NotBeNull("the chart part must be a real OPC part");
        }

        // [Content_Types].xml declares an Override for the chart part with the chart content type.
        var types = EntryXml(docx, "[Content_Types].xml");
        types.Root!.Elements(Ct + "Override")
            .Should().ContainSingle(o =>
                o.Attribute("PartName")!.Value == "/word/charts/chart1.xml"
                && o.Attribute("ContentType")!.Value == ChartContentType);

        // document.xml.rels carries a chart relationship pointing at the part.
        var rels = EntryXml(docx, "word/_rels/document.xml.rels");
        var chartRel = rels.Root!.Elements(Rel + "Relationship")
            .Single(r => r.Attribute("Type")!.Value.EndsWith("/chart", System.StringComparison.Ordinal));
        chartRel.Attribute("Target")!.Value.Should().Be("charts/chart1.xml");

        // document.xml references that relationship from an inline c:chart drawing.
        var documentXml = EntryXml(docx, "word/document.xml");
        var cChart = documentXml.Descendants(C + "chart").Single();
        cChart.Attribute(R + "id")!.Value.Should().Be(chartRel.Attribute("Id")!.Value);
    }

    [Fact]
    public void ChartPart_EmitsBarChartWithStringAndNumberCaches()
    {
        var docx = WriteBytes(SingleColumnChartDocument());
        var chartXml = EntryXml(docx, "word/charts/chart1.xml");

        var barChart = chartXml.Descendants(C + "barChart").Should().ContainSingle().Subject;
        // Column charts use barDir "col".
        barChart.Element(C + "barDir")!.Attribute("val")!.Value.Should().Be("col");

        var ser = barChart.Elements(C + "ser").Should().ContainSingle().Subject;
        // Category labels live in a c:cat string cache; values in a c:val number cache.
        ser.Element(C + "cat")!.Descendants(C + "strCache").Should().ContainSingle();
        ser.Element(C + "val")!.Descendants(C + "numCache").Should().ContainSingle();
    }

    [Fact]
    public void BarChart_RoundTripsAsHorizontalKind()
    {
        var chart = Chart.Create(ChartKind.Bar, ["A", "B"], [1.0, 2.0]);
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromChart(chart));
        doc.Blocks.Add(paragraph);

        var read = RoundTrip(doc);

        read.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!.Kind.Should().Be(ChartKind.Bar);
    }

    [Fact]
    public void LineAndPieCharts_RoundTripTheirKinds()
    {
        foreach (var kind in new[] { ChartKind.Line, ChartKind.Pie })
        {
            var chart = Chart.Create(kind, ["X", "Y"], [3.0, 4.0]);
            var doc = new TextDocument();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromChart(chart));
            doc.Blocks.Add(paragraph);

            var read = RoundTrip(doc);

            read.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!.Kind.Should().Be(kind);
        }
    }

    [Fact]
    public void TitlelessChart_RoundTripsWithNullTitle()
    {
        var chart = Chart.Create(ChartKind.Column, ["A"], [1.0]);
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromChart(chart));
        doc.Blocks.Add(paragraph);

        var read = RoundTrip(doc);

        read.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!.Title.Should().BeNull();
    }

    [Fact]
    public void MultiSeriesColumnChart_AllSeriesSurviveRoundTrip()
    {
        var chart = new Chart { Kind = ChartKind.Column, Title = "Sales" };
        chart.Categories.AddRange(["Jan", "Feb"]);
        chart.Series.Add(new ChartSeries("North", [5.0, 6.0]));
        chart.Series.Add(new ChartSeries("South", [7.0, 8.0]));
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromChart(chart));
        doc.Blocks.Add(paragraph);

        var read = RoundTrip(doc);

        var roundTripped = read.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        roundTripped.Series.Should().HaveCount(2);
        roundTripped.Series[0].Name.Should().Be("North");
        roundTripped.Series[0].Values.Should().Equal(5.0, 6.0);
        roundTripped.Series[1].Name.Should().Be("South");
        roundTripped.Series[1].Values.Should().Equal(7.0, 8.0);
    }

    [Fact]
    public void Chart_RoundTripsInsideTableCell()
    {
        // Charts are an inline run mark, so they must flow through table cells like any other run.
        var table = Table.Create(1, 1);
        var chart = Chart.Create(ChartKind.Column, ["A", "B"], [9.0, 12.0], title: "Cell Chart");
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FromChart(chart));
        var doc = new TextDocument();
        doc.Blocks.Add(table);

        var read = RoundTrip(doc);

        var cellParagraph = ((Table)read.Blocks.Single()).Rows[0].Cells[0].Paragraphs.Single();
        var roundTripped = cellParagraph.Runs.Single(r => r.Chart is not null).Chart!;
        roundTripped.Title.Should().Be("Cell Chart");
        roundTripped.Series.Single().Values.Should().Equal(9.0, 12.0);
    }

    // --- F1: editable chart data (embedded companion workbook + c:externalData) ---

    [Fact]
    public void Chart_EmbeddedWorkbookExternalDataAndChartPartRels_ArePresentInZip()
    {
        var docx = WriteBytes(SingleColumnChartDocument());

        using (var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read))
        {
            // The embedded companion workbook part exists.
            zip.GetEntry("word/embeddings/Microsoft_Excel_Worksheet1.xlsx")
                .Should().NotBeNull("the chart must carry an editable companion workbook");
            // The chart part has its own _rels referencing that workbook via a "package" relationship.
            zip.GetEntry("word/charts/_rels/chart1.xml.rels")
                .Should().NotBeNull("the chart part must own a _rels pointing at its workbook");
        }

        // [Content_Types].xml declares the xlsx Default so the workbook part is typed.
        var types = EntryXml(docx, "[Content_Types].xml");
        types.Root!.Elements(Ct + "Default")
            .Should().Contain(d =>
                d.Attribute("Extension")!.Value == "xlsx"
                && d.Attribute("ContentType")!.Value == "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");

        // The chart-part relationship targets the workbook with the "package" relationship type.
        var chartRels = EntryXml(docx, "word/charts/_rels/chart1.xml.rels");
        var pkgRel = chartRels.Root!.Elements(Rel + "Relationship")
            .Single(r => r.Attribute("Type")!.Value.EndsWith("/package", System.StringComparison.Ordinal));
        pkgRel.Attribute("Target")!.Value.Should().Be("../embeddings/Microsoft_Excel_Worksheet1.xlsx");

        // The chart XML carries c:externalData wired to that relationship id.
        var chartXml = EntryXml(docx, "word/charts/chart1.xml");
        var externalData = chartXml.Descendants(C + "externalData").Should().ContainSingle().Subject;
        externalData.Attribute(R + "id")!.Value.Should().Be(pkgRel.Attribute("Id")!.Value);
    }

    [Fact]
    public void EmbeddedWorkbook_ContainsCategoriesAndSeriesData()
    {
        var docx = WriteBytes(SingleColumnChartDocument());

        // The embedded part is itself a ZIP (OPC); open it and read the worksheet's inline-string cells.
        byte[] xlsxBytes;
        using (var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read))
        using (var entry = zip.GetEntry("word/embeddings/Microsoft_Excel_Worksheet1.xlsx")!.Open())
        using (var buffer = new MemoryStream())
        {
            entry.CopyTo(buffer);
            xlsxBytes = buffer.ToArray();
        }

        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XDocument sheet;
        using (var xlsx = new ZipArchive(new MemoryStream(xlsxBytes), ZipArchiveMode.Read))
        using (var sheetStream = xlsx.GetEntry("xl/worksheets/sheet1.xml")!.Open())
            sheet = XDocument.Load(sheetStream);

        var texts = sheet.Descendants(s + "t").Select(t => t.Value).ToList();
        var numbers = sheet.Descendants(s + "v").Select(v => v.Value).ToList();

        // Series name header + category labels are inline strings; the values are numeric cells.
        texts.Should().Contain("Revenue");
        texts.Should().Contain(new[] { "Q1", "Q2", "Q3" });
        numbers.Should().Contain(new[] { "10", "25.5", "17" });
    }

    [Theory]
    [InlineData(ChartKind.Scatter)]
    [InlineData(ChartKind.Area)]
    [InlineData(ChartKind.Doughnut)]
    public void RicherChartKinds_RoundTripTheirKindAndData(ChartKind kind)
    {
        var chart = Chart.Create(kind, ["1", "2", "3"], [4.0, 5.0, 6.0], seriesName: "S", title: "T");
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromChart(chart));
        doc.Blocks.Add(paragraph);

        var read = RoundTrip(doc);

        var roundTripped = read.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        roundTripped.Kind.Should().Be(kind);
        roundTripped.Title.Should().Be("T");
        roundTripped.Categories.Should().Equal("1", "2", "3");
        roundTripped.Series.Single().Values.Should().Equal(4.0, 5.0, 6.0);
    }

    [Fact]
    public void ScatterChart_EmitsScatterChartWithXValAndYVal()
    {
        var chart = Chart.Create(ChartKind.Scatter, ["1", "2"], [3.0, 4.0], seriesName: "S");
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromChart(chart));
        doc.Blocks.Add(paragraph);

        var docx = WriteBytes(doc);
        var chartXml = EntryXml(docx, "word/charts/chart1.xml");

        var scatter = chartXml.Descendants(C + "scatterChart").Should().ContainSingle().Subject;
        scatter.Element(C + "scatterStyle")!.Attribute("val")!.Value.Should().Be("marker");
        var ser = scatter.Elements(C + "ser").Should().ContainSingle().Subject;
        ser.Element(C + "xVal")!.Descendants(C + "numCache").Should().ContainSingle();
        ser.Element(C + "yVal")!.Descendants(C + "numCache").Should().ContainSingle();
    }

    [Fact]
    public void LegendAndAxisTitles_RoundTrip()
    {
        var chart = Chart.Create(ChartKind.Column, ["A", "B"], [1.0, 2.0], title: "T");
        chart.ShowLegend = true;
        chart.CategoryAxisTitle = "Quarter";
        chart.ValueAxisTitle = "USD";
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromChart(chart));
        doc.Blocks.Add(paragraph);

        var read = RoundTrip(doc);

        var roundTripped = read.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        roundTripped.ShowLegend.Should().BeTrue();
        roundTripped.CategoryAxisTitle.Should().Be("Quarter");
        roundTripped.ValueAxisTitle.Should().Be("USD");
    }

    [Fact]
    public void ChartWithoutLegendOrAxisTitles_RoundTripsWithDefaultsOff()
    {
        var read = RoundTrip(SingleColumnChartDocument());

        var chart = read.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        chart.ShowLegend.Should().BeFalse();
        chart.CategoryAxisTitle.Should().BeNull();
        chart.ValueAxisTitle.Should().BeNull();
    }

    [Fact]
    public void TwoCharts_GetDistinctPartsAndRelationships()
    {
        var doc = new TextDocument();
        var p1 = new Paragraph();
        p1.Runs.Add(Run.FromChart(Chart.Create(ChartKind.Column, ["A"], [1.0], title: "First")));
        var p2 = new Paragraph();
        p2.Runs.Add(Run.FromChart(Chart.Create(ChartKind.Bar, ["B"], [2.0], title: "Second")));
        doc.Blocks.Add(p1);
        doc.Blocks.Add(p2);

        var docx = WriteBytes(doc);
        using (var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read))
        {
            zip.GetEntry("word/charts/chart1.xml").Should().NotBeNull();
            zip.GetEntry("word/charts/chart2.xml").Should().NotBeNull();
            // Each chart gets its own companion workbook + part rels (F1).
            zip.GetEntry("word/embeddings/Microsoft_Excel_Worksheet1.xlsx").Should().NotBeNull();
            zip.GetEntry("word/embeddings/Microsoft_Excel_Worksheet2.xlsx").Should().NotBeNull();
            zip.GetEntry("word/charts/_rels/chart1.xml.rels").Should().NotBeNull();
            zip.GetEntry("word/charts/_rels/chart2.xml.rels").Should().NotBeNull();
        }

        var read = DocxReader.Read(new MemoryStream(docx));
        var charts = read.Paragraphs.SelectMany(p => p.Runs).Where(r => r.Chart is not null).Select(r => r.Chart!).ToList();
        charts.Should().HaveCount(2);
        charts[0].Title.Should().Be("First");
        charts[0].Kind.Should().Be(ChartKind.Column);
        charts[1].Title.Should().Be("Second");
        charts[1].Kind.Should().Be(ChartKind.Bar);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ImportedCharts_SharedWorkbookSeriesEditsPreserveReferencesAndCaches(bool separateColumns, bool editSecond)
    {
        var source = SingleColumnChartDocument();
        var second = new Paragraph();
        second.Runs.Add(Run.FromChart(Chart.Create(ChartKind.Bar, ["Q1", "Q2", "Q3"],
            [10, 25.5, 17], seriesName: "Revenue", title: "Second")));
        source.Blocks.Add(second);
        var original = WriteBytes(source);
        const string chart1 = "word/charts/chart1.xml";
        const string chart2 = "word/charts/chart2.xml";
        const string rel1 = "word/charts/_rels/chart1.xml.rels";
        const string rel2 = "word/charts/_rels/chart2.xml.rels";
        const string book = "word/embeddings/Microsoft_Excel_Worksheet1.xlsx";
        var firstTarget = EntryXml(original, rel1).Root!.Elements(Rel + "Relationship").Single().Attribute("Target")!.Value;
        var secondRels = EntryXml(original, rel2);
        secondRels.Root!.Elements(Rel + "Relationship").Single().SetAttributeValue("Target", firstTarget);
        original = ReplaceEntryXml(original, rel2, secondRels);
        var secondXml = EntryXml(original, chart2);
        secondXml.Root!.AddFirst(new XComment("retain second chart detail"));
        var workbook = EntryBytes(original, book);
        const string sheetPath = "xl/worksheets/sheet1.xml";
        var sheet = EntryXml(workbook, sheetPath);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        if (separateColumns)
        {
            secondXml.Descendants(C + "val").Single().Descendants(C + "f").Single().Value = "Sheet1!$C$2:$C$4";
            foreach (var cell in sheet.Descendants(s + "c").Where(c => (string?)c.Attribute("r") is "B2" or "B3" or "B4").ToArray())
            {
                var copy = new XElement(cell);
                copy.SetAttributeValue("r", "C" + ((string)cell.Attribute("r")!)[1..]);
                cell.AddAfterSelf(copy);
            }
        }
        var row = sheet.Descendants(s + "row").First();
        row.Add(new XElement(s + "c", new XAttribute("r", "Z1"), new XAttribute("t", "inlineStr"),
            new XElement(s + "is", new XElement(s + "t", "Unrelated workbook content"))));
        workbook = ReplaceEntryXml(workbook, sheetPath, sheet);
        original = ReplaceEntryBytes(ReplaceEntryXml(original, chart2, secondXml), book, workbook);

        using var input = new MemoryStream(original);
        var document = DocxReader.Read(input);
        var charts = document.Paragraphs.SelectMany(p => p.Runs).Where(r => r.Chart is not null).Select(r => r.Chart!).ToArray();
        charts.Should().HaveCount(2);
        charts[0].Series[0].Values[0] = 42;
        if (editSecond)
            charts[1].Series[0].Values[1] = 77;
        var saved = WriteBytes(document);

        EntryXml(saved, rel1).ToString().Should().Be(EntryXml(saved, rel2).ToString());
        EntryXml(saved, chart2).DescendantNodes().OfType<XComment>().Should().ContainSingle(c => c.Value == "retain second chart detail");
        var savedSheet = EntryXml(EntryBytes(saved, book), sheetPath);
        string Cell(string address) => savedSheet.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == address)
            .Descendants().Last().Value;
        Cell("B2").Should().Be("42");
        Cell(separateColumns ? "C3" : "B3").Should().Be(editSecond ? "77" : "25.5");
        Cell("Z1").Should().Be("Unrelated workbook content");
        using var reopened = new MemoryStream(saved);
        var roundTrip = DocxReader.Read(reopened).Paragraphs.SelectMany(p => p.Runs)
            .Where(r => r.Chart is not null).Select(r => r.Chart!).ToArray();
        roundTrip[0].Series.Single().Values.Should().Equal(42, !separateColumns && editSecond ? 77 : 25.5, 17);
        roundTrip[1].Series.Single().Values.Should().Equal(separateColumns ? 10 : 42, editSecond ? 77 : 25.5, 17);
        EntryXml(saved, chart1).Descendants(C + "val").Single().Descendants(C + "f").Single().Value.Should().Be("Sheet1!$B$2:$B$4");
        EntryXml(saved, chart2).Descendants(C + "val").Single().Descendants(C + "f").Single().Value
            .Should().Be(separateColumns ? "Sheet1!$C$2:$C$4" : "Sheet1!$B$2:$B$4");
    }

    private static byte[] EntryBytes(byte[] package, string path)
    {
        using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        using var entry = zip.GetEntry(path)!.Open();
        using var buffer = new MemoryStream();
        entry.CopyTo(buffer);
        return buffer.ToArray();
    }

    [Fact]
    public void ImportedCharts_SharedWorkbookConflictingCellEditsAreRejected()
    {
        var source = SingleColumnChartDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromChart(Chart.Create(ChartKind.Column, ["Q1", "Q2", "Q3"],
            [10, 25.5, 17], seriesName: "Revenue")));
        source.Blocks.Add(paragraph);
        var original = WriteBytes(source);
        const string firstRel = "word/charts/_rels/chart1.xml.rels";
        const string secondRel = "word/charts/_rels/chart2.xml.rels";
        var target = EntryXml(original, firstRel).Root!.Elements(Rel + "Relationship").Single().Attribute("Target")!.Value;
        var rel = EntryXml(original, secondRel);
        rel.Root!.Elements(Rel + "Relationship").Single().SetAttributeValue("Target", target);
        using var input = new MemoryStream(ReplaceEntryXml(original, secondRel, rel));
        var document = DocxReader.Read(input);
        var charts = document.Paragraphs.SelectMany(p => p.Runs).Where(r => r.Chart is not null).Select(r => r.Chart!).ToArray();
        charts[0].Series[0].Values[0] = 42;
        charts[1].Series[0].Values[0] = 99;
        Action save = () => WriteBytes(document);
        save.Should().Throw<InvalidOperationException>().WithMessage("*conflicting edits*same cell*");
    }

    [Fact]
    public void ImportedCharts_SharedWorkbookShrinkDoesNotDeleteOtherChartData()
    {
        var source = SingleColumnChartDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromChart(Chart.Create(ChartKind.Column, ["Q1", "Q2", "Q3"],
            [10, 25.5, 17], seriesName: "Revenue")));
        source.Blocks.Add(paragraph);
        var original = WriteBytes(source);
        const string firstRel = "word/charts/_rels/chart1.xml.rels";
        const string secondRel = "word/charts/_rels/chart2.xml.rels";
        const string book = "word/embeddings/Microsoft_Excel_Worksheet1.xlsx";
        var rel = EntryXml(original, secondRel);
        rel.Root!.Elements(Rel + "Relationship").Single().SetAttributeValue("Target",
            EntryXml(original, firstRel).Root!.Elements(Rel + "Relationship").Single().Attribute("Target")!.Value);
        original = ReplaceEntryXml(original, secondRel, rel);
        using var input = new MemoryStream(original);
        var document = DocxReader.Read(input);
        var chart = document.Paragraphs.SelectMany(p => p.Runs).First(r => r.Chart is not null).Chart!;
        chart.Categories.RemoveAt(2);
        chart.Series[0].Values.RemoveAt(2);
        var saved = WriteBytes(document);
        EntryBytes(saved, book).Should().Equal(EntryBytes(original, book));
        EntryXml(saved, "word/charts/chart2.xml").ToString().Should().Be(EntryXml(original, "word/charts/chart2.xml").ToString());
        using var reopened = new MemoryStream(saved);
        var charts = DocxReader.Read(reopened).Paragraphs.SelectMany(p => p.Runs).Where(r => r.Chart is not null).Select(r => r.Chart!).ToArray();
        charts[0].Series.Single().Values.Should().Equal(10, 25.5);
        charts[1].Series.Single().Values.Should().Equal(10, 25.5, 17);
    }

    // ── Chart Design galleries round-trip (StyleId / ColorSchemeId / QuickLayoutId) ──

    [Fact]
    public void ChartStyleId_RoundTripsViaC_StyleElement()
    {
        var chart = Chart.Create(ChartKind.Column, ["A", "B"], [1.0, 2.0]);
        chart.StyleId = 3; // Style 3
        var doc = new TextDocument();
        var p = new Paragraph();
        p.Runs.Add(Run.FromChart(chart));
        doc.Blocks.Add(p);

        var docx = WriteBytes(doc);

        // The chart part must carry a c:style element with val="3".
        var chartXml = EntryXml(docx, "word/charts/chart1.xml");
        var styleElem = chartXml.Descendants(C + "style").Should().ContainSingle().Subject;
        styleElem.Attribute("val")!.Value.Should().Be("3");

        // And the reader must recover it.
        var read = RoundTrip(doc);
        var roundTripped = read.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        roundTripped.StyleId.Should().Be(3);
    }

    [Fact]
    public void ChartColorSchemeId_RoundTripsViaFreewExtension()
    {
        var chart = Chart.Create(ChartKind.Column, ["A", "B"], [1.0, 2.0]);
        chart.ColorSchemeId = "mono-blue";
        var doc = new TextDocument();
        var p = new Paragraph();
        p.Runs.Add(Run.FromChart(chart));
        doc.Blocks.Add(p);

        var docx = WriteBytes(doc);

        // The chart part must carry a schema-valid private c:ext URI.
        var chartXml = EntryXml(docx, "word/charts/chart1.xml");
        var extensionUri = chartXml.Descendants(C + "ext").Should().ContainSingle()
            .Which.Attribute("uri")!.Value;
        extensionUri.Should().Be("urn:freew:chart-design:2026#colorScheme=mono-blue");
        var series = chartXml.Descendants(C + "ser").Should().ContainSingle().Subject;
        series.Elements(C + "dPt").Should().HaveCount(2);
        series
            .Element(C + "dPt")!
            .Descendants(A + "srgbClr")
            .Should().ContainSingle()
            .Which.Attribute("val")!.Value.Should().Be("214A82");

        // And the reader must recover it.
        var read = RoundTrip(doc);
        var roundTripped = read.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        roundTripped.ColorSchemeId.Should().Be("mono-blue");
    }

    [Fact]
    public void ChartQuickLayoutId_RoundTripsViaFreewExtension()
    {
        var chart = Chart.Create(ChartKind.Column, ["A", "B"], [1.0, 2.0]);
        chart.QuickLayoutId = 5;
        var doc = new TextDocument();
        var p = new Paragraph();
        p.Runs.Add(Run.FromChart(chart));
        doc.Blocks.Add(p);

        var docx = WriteBytes(doc);

        // The chart part must carry a schema-valid private c:ext URI.
        var chartXml = EntryXml(docx, "word/charts/chart1.xml");
        var extensionUri = chartXml.Descendants(C + "ext").Should().ContainSingle()
            .Which.Attribute("uri")!.Value;
        extensionUri.Should().Be("urn:freew:chart-design:2026#quickLayout=5");

        // And the reader must recover it.
        var read = RoundTrip(doc);
        var roundTripped = read.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        roundTripped.QuickLayoutId.Should().Be(5);
    }

    [Fact]
    public void LegacyChartDesignExtension_IsStillRead()
    {
        var docx = WriteBytes(SingleColumnChartDocument());
        var chartXml = EntryXml(docx, "word/charts/chart1.xml");
        XNamespace freew = "http://schemas.freew.dev/chart-design/2026";
        chartXml.Root!.Add(new XElement(C + "extLst",
            new XElement(C + "ext",
                new XAttribute("uri", "{FW-ChartDesign-2026}"),
                new XElement(freew + "colorScheme", new XAttribute("id", "colorful3")),
                new XElement(freew + "quickLayout", new XAttribute("id", "9")))));

        docx = ReplaceEntryXml(docx, "word/charts/chart1.xml", chartXml);
        using var stream = new MemoryStream(docx);
        var read = DocxReader.Read(stream);
        var chart = read.Paragraphs.Single().Runs.Single(run => run.Chart is not null).Chart!;

        chart.ColorSchemeId.Should().Be("colorful3");
        chart.QuickLayoutId.Should().Be(9);
    }

    [Fact]
    public void ChartDataLabels_EmitsStandardShowValWhenStyleRequestsThem()
    {
        var chart = Chart.Create(ChartKind.Column, ["A", "B"], [1.0, 2.0]);
        chart.StyleId = 7;
        chart.QuickLayoutId = 9;
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromChart(chart));
        doc.Blocks.Add(paragraph);

        var chartXml = EntryXml(WriteBytes(doc), "word/charts/chart1.xml");
        var labels = chartXml.Descendants(C + "dLbls").Should().ContainSingle().Subject;
        labels.Element(C + "showVal")!.Attribute("val")!.Value.Should().Be("1");
        labels.Element(C + "showLegendKey")!.Attribute("val")!.Value.Should().Be("0");
        labels.Element(C + "showCatName")!.Attribute("val")!.Value.Should().Be("0");
        labels.Element(C + "showSerName")!.Attribute("val")!.Value.Should().Be("0");
        var plotArea = chartXml.Descendants(C + "plotArea").Should().ContainSingle().Subject;
        plotArea.Element(C + "spPr").Should().NotBeNull();
        var plotProperties = plotArea.Element(C + "spPr")!;
        plotProperties.Descendants(A + "solidFill").Should().ContainSingle();
    }

    [Fact]
    public void AllThreeGalleryIds_RoundTripTogether()
    {
        var chart = Chart.Create(ChartKind.Line, ["X", "Y"], [3.0, 4.0]);
        chart.StyleId = 7;
        chart.ColorSchemeId = "colorful3";
        chart.QuickLayoutId = 9;
        var doc = new TextDocument();
        var p = new Paragraph();
        p.Runs.Add(Run.FromChart(chart));
        doc.Blocks.Add(p);

        var read = RoundTrip(doc);
        var roundTripped = read.Paragraphs.Single().Runs.Single(r => r.Chart is not null).Chart!;
        roundTripped.StyleId.Should().Be(7);
        roundTripped.ColorSchemeId.Should().Be("colorful3");
        roundTripped.QuickLayoutId.Should().Be(9);
    }

    [Fact]
    public void DefaultStyleIdZero_DoesNotEmitC_StyleElement()
    {
        // When StyleId == 0 (default) the writer must omit c:style so existing docx output stays clean.
        var chart = Chart.Create(ChartKind.Column, ["A"], [1.0]);
        // chart.StyleId is 0 by default
        var doc = new TextDocument();
        var p = new Paragraph();
        p.Runs.Add(Run.FromChart(chart));
        doc.Blocks.Add(p);

        var docx = WriteBytes(doc);
        var chartXml = EntryXml(docx, "word/charts/chart1.xml");
        chartXml.Descendants(C + "style").Should().BeEmpty("StyleId 0 (default) must not emit c:style");
    }
}
