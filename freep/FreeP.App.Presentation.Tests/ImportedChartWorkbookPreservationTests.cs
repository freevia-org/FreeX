using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using FreeP.Core.IO;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class ImportedChartWorkbookPreservationTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace T = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    [Theory]
    [InlineData(false, false, false, null, false)]
    [InlineData(true, false, false, null, false)]
    [InlineData(true, true, false, null, false)]
    [InlineData(false, false, true, null, false)]
    [InlineData(false, false, false, "array", false)]
    [InlineData(false, false, false, "dataTable", false)]
    [InlineData(false, false, false, null, true)]
    public void EditingImportedChartPreservesOtherWorkbookPartsAndCellFormatting(
        bool editFormula, bool sharedFormula, bool dependent, string? formulaRangeType, bool macroSource)
    {
        bool arrayFollower = formulaRangeType is not null;
        var deck = new Presentation();
        var slide = new Slide();
        var chart = new ChartShape { ChartType = ChartType.ColumnClustered, RegenerateWorkbookOnSave = true };
        chart.Categories.AddRange(["Q1", "Q2", "Q3"]);
        var series = new ChartSeries { Name = "Sales" };
        series.Values.AddRange([100, 200, 150]);
        chart.Series.Add(series);
        slide.Shapes.Add(new SlideShape { Id = 7, Kind = SlideShapeKind.Chart, Chart = chart,
            ExtentCxEmu = 5486400, ExtentCyEmu = 3657600 });
        deck.Slides.Add(slide);

        using var initial = new MemoryStream();
        PptxPackageWriter.Write(deck, initial);
        var package = Unpack(initial.ToArray());
        const string embedded = "ppt/embeddings/chartWorkbook1.xlsx";
        var workbook = Unpack(package[embedded]);

        // Make an imported workbook with a non-default sheet name, styled data
        // and a second sheet containing an unrelated formula.
        var book = Xml(workbook["xl/workbook.xml"]);
        book.Descendants(S + "sheet").Single().SetAttributeValue("name", "Sales Data");
        book.Descendants(S + "sheets").Single().Add(new XElement(S + "sheet",
            new XAttribute("name", "Analysis"), new XAttribute("sheetId", 2), new XAttribute(R + "id", "rId3")));
        workbook["xl/workbook.xml"] = Bytes(book);
        var rels = Xml(workbook["xl/_rels/workbook.xml.rels"]);
        rels.Root!.Add(new XElement(P + "Relationship", new XAttribute("Id", "rId3"),
            new XAttribute("Type", R.NamespaceName + "/worksheet"), new XAttribute("Target", "worksheets/sheet2.xml")));
        workbook["xl/_rels/workbook.xml.rels"] = Bytes(rels);
        var types = Xml(workbook["[Content_Types].xml"]);
        types.Root!.Add(new XElement(T + "Override", new XAttribute("PartName", "/xl/worksheets/sheet2.xml"),
            new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")));
        workbook["[Content_Types].xml"] = Bytes(types);
        var styles = Xml(workbook["xl/styles.xml"]);
        var xfs = styles.Root!.Element(S + "cellXfs")!;
        var styled = new XElement(xfs.Elements(S + "xf").First());
        styled.SetAttributeValue("numFmtId", 4);
        styled.SetAttributeValue("applyNumberFormat", 1);
        xfs.Add(styled);
        xfs.SetAttributeValue("count", xfs.Elements(S + "xf").Count());
        workbook["xl/styles.xml"] = Bytes(styles);
        var sheet = Xml(workbook["xl/worksheets/sheet1.xml"]);
        sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "B2").SetAttributeValue("s", 1);
        var anchorFormula = new XElement(S + "f", dependent ? "B2*2" : "100*2");
        if (sharedFormula)
        {
            anchorFormula.SetAttributeValue("t", "shared");
            anchorFormula.SetAttributeValue("si", "0");
            anchorFormula.SetAttributeValue("ref", "B3:B3");
        }
        if (arrayFollower)
        {
            anchorFormula.SetAttributeValue("t", formulaRangeType);
            anchorFormula.SetAttributeValue("ref", "B3:B4");
        }
        if (editFormula || dependent || arrayFollower)
            sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "B3").AddFirst(anchorFormula);
        // The workbook has newer data than the chart cache. An unrelated chart
        // edit must not restore the stale cached value to the workbook.
        if (!arrayFollower)
            sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "B4")
                .Element(S + "v")!.Value = "777";
        workbook["xl/worksheets/sheet1.xml"] = Bytes(sheet);
        workbook["xl/worksheets/sheet2.xml"] = Bytes(new XDocument(new XElement(S + "worksheet",
            new XElement(S + "sheetData", new XElement(S + "row", new XAttribute("r", 1),
                new XElement(S + "c", new XAttribute("r", "A1"), new XElement(S + "f", "SUM('Sales Data'!B2:B4)"),
                    new XElement(S + "v", 450)))))));
        var chartXml = Xml(package["ppt/charts/chart1.xml"]);
        foreach (var formula in chartXml.Descendants(C + "f"))
            formula.Value = formula.Value.Replace("ChartData!", "'Sales Data'!", StringComparison.Ordinal);
        package["ppt/charts/chart1.xml"] = Bytes(chartXml);
        package[embedded] = Pack(workbook);
        if (macroSource)
        {
            package["ppt/embeddings/chartWorkbook1.xlsm"] = package[embedded];
            package.Remove(embedded);
            const string chartRels = "ppt/charts/_rels/chart1.xml.rels";
            var chartRelationships = Xml(package[chartRels]);
            var target = chartRelationships.Root!.Elements(P + "Relationship")
                .Single(r => ((string?)r.Attribute("Target"))?.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) == true);
            target.SetAttributeValue("Target", ((string)target.Attribute("Target")!).Replace(".xlsx", ".xlsm", StringComparison.OrdinalIgnoreCase));
            package[chartRels] = Bytes(chartRelationships);
        }

        using var imported = new MemoryStream(Pack(package));
        var loaded = PptxPackageReader.Read(imported);
        var editor = new EditingSession(loaded, new PresentationCommandBus(loaded));
        editor.SelectSlide(0);
        editor.Select(7);
        editor.SetChartValue(0, 0, 999);
        if (editFormula) editor.SetChartValue(0, 1, 333);
        if (arrayFollower) editor.SetChartValue(0, 2, 333);
        using var saved = new MemoryStream();
        if (sharedFormula || dependent || arrayFollower || macroSource)
        {
            Assert.Throws<InvalidDataException>(() => PptxPackageWriter.Write(loaded, saved));
            return;
        }
        PptxPackageWriter.Write(loaded, saved);

        var savedPackage = Unpack(saved.ToArray());
        var savedWorkbook = Unpack(savedPackage[embedded]);
        var savedBook = Xml(savedWorkbook["xl/workbook.xml"]);
        var calc = savedBook.Root!.Element(S + "calcPr")!;
        Assert.Equal("auto", (string?)calc.Attribute("calcMode"));
        Assert.Equal("1", (string?)calc.Attribute("fullCalcOnLoad"));
        Assert.Equal("1", (string?)calc.Attribute("forceFullCalc"));
        Assert.Equal(workbook["xl/styles.xml"], savedWorkbook["xl/styles.xml"]);
        Assert.Equal(workbook["xl/worksheets/sheet2.xml"], savedWorkbook["xl/worksheets/sheet2.xml"]);
        var savedSheet = Xml(savedWorkbook["xl/worksheets/sheet1.xml"]);
        var formulaCell = savedSheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "B3");
        Assert.Null(formulaCell.Element(S + "f"));
        Assert.Equal(editFormula ? "333" : "200", (string?)formulaCell.Element(S + "v"));
        Assert.Equal("777", (string?)savedSheet.Descendants(S + "c")
            .Single(c => (string?)c.Attribute("r") == "B4").Element(S + "v"));
        var editedCell = savedSheet.Descendants(S + "c")
            .Single(c => (string?)c.Attribute("r") == "B2");
        Assert.Equal("1", (string?)editedCell.Attribute("s"));
        Assert.Equal("999", (string?)editedCell.Element(S + "v"));
        Assert.Contains(Xml(savedPackage["ppt/charts/chart1.xml"]).Descendants(C + "f"),
            f => f.Value == "'Sales Data'!$B$2:$B$4");
        saved.Position = 0;
        var reopened = PptxPackageReader.Read(saved);
        Assert.Equal(999d, reopened.Slides[0].Shapes.Single(s => s.Id == 7).Chart!.Series[0].Values[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedScatterXRangeIsPreservedOrConflictingWorkbookEditIsRejected(bool diverged)
    {
        var deck = new Presentation();
        var slide = new Slide();
        var chart = new ChartShape { ChartType = ChartType.Scatter, RegenerateWorkbookOnSave = true };
        var first = new ChartSeries { Name = "First" };
        first.XValues.AddRange([1, 2, 3]);
        first.Values.AddRange([10, 20, 30]);
        var second = new ChartSeries { Name = "Second" };
        second.XValues.AddRange([1, 2, 3]);
        second.Values.AddRange([40, 50, 60]);
        chart.Series.Add(first);
        chart.Series.Add(second);
        slide.Shapes.Add(new SlideShape { Id = 7, Kind = SlideShapeKind.Chart, Chart = chart,
            ExtentCxEmu = 5486400, ExtentCyEmu = 3657600 });
        deck.Slides.Add(slide);

        using var initial = new MemoryStream();
        PptxPackageWriter.Write(deck, initial);
        var package = Unpack(initial.ToArray());
        var chartXml = Xml(package["ppt/charts/chart1.xml"]);
        var xRefs = chartXml.Descendants(C + "xVal").SelectMany(x => x.Descendants(C + "f")).ToArray();
        Assert.Equal(2, xRefs.Length);
        xRefs[1].Value = xRefs[0].Value;
        package["ppt/charts/chart1.xml"] = Bytes(chartXml);
        const string embedded = "ppt/embeddings/chartWorkbook1.xlsx";
        var workbook = Unpack(package[embedded]);
        var sheet = Xml(workbook["xl/worksheets/sheet1.xml"]);
        if (diverged)
        {
            sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "B2")
                .Element(S + "v")!.Value = "123";
            workbook["xl/worksheets/sheet1.xml"] = Bytes(sheet);
        }
        package[embedded] = Pack(workbook);

        using var imported = new MemoryStream(Pack(package));
        var loaded = PptxPackageReader.Read(imported);
        var editor = new EditingSession(loaded, new PresentationCommandBus(loaded));
        editor.SelectSlide(0);
        editor.Select(7);
        editor.SetChartValue(0, 0, 999);
        using var saved = new MemoryStream();
        if (diverged)
        {
            Assert.Throws<InvalidDataException>(() => PptxPackageWriter.Write(loaded, saved));
            return;
        }
        PptxPackageWriter.Write(loaded, saved);
        var savedPackage = Unpack(saved.ToArray());
        var savedRefs = Xml(savedPackage["ppt/charts/chart1.xml"]).Descendants(C + "xVal")
            .SelectMany(x => x.Descendants(C + "f")).Select(f => f.Value).ToArray();
        Assert.Equal(2, savedRefs.Length);
        Assert.Equal(savedRefs[0], savedRefs[1]);
        var savedSheet = Xml(Unpack(savedPackage[embedded])["xl/worksheets/sheet1.xml"]);
        Assert.Equal("999", (string?)savedSheet.Descendants(S + "c")
            .Single(c => (string?)c.Attribute("r") == "B2").Element(S + "v"));
        // The now-unreferenced second X column must not be discarded.
        Assert.Equal("1", (string?)savedSheet.Descendants(S + "c")
            .Single(c => (string?)c.Attribute("r") == "C2").Element(S + "v"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReorderedNoncontiguousSeriesKeepTheirOriginalWorkbookIdentity(bool duplicateIndex)
    {
        var deck = new Presentation();
        var slide = new Slide();
        var chart = new ChartShape { ChartType = ChartType.ColumnClustered, RegenerateWorkbookOnSave = true };
        chart.Categories.AddRange(["Q1", "Q2"]);
        var first = new ChartSeries { Name = "First" };
        first.Values.AddRange([10, 20]);
        var second = new ChartSeries { Name = "Second" };
        second.Values.AddRange([30, 40]);
        chart.Series.Add(first);
        chart.Series.Add(second);
        slide.Shapes.Add(new SlideShape { Id = 7, Kind = SlideShapeKind.Chart, Chart = chart,
            ExtentCxEmu = 5486400, ExtentCyEmu = 3657600 });
        deck.Slides.Add(slide);

        using var initial = new MemoryStream();
        PptxPackageWriter.Write(deck, initial);
        var package = Unpack(initial.ToArray());
        var chartXml = Xml(package["ppt/charts/chart1.xml"]);
        var series = chartXml.Descendants(C + "ser").ToArray();
        series[0].Element(C + "idx")!.SetAttributeValue("val", "05");
        series[0].Element(C + "order")!.SetAttributeValue("val", 1);
        series[1].Element(C + "idx")!.SetAttributeValue("val", duplicateIndex ? "005" : "009");
        series[1].Element(C + "order")!.SetAttributeValue("val", 0);
        package["ppt/charts/chart1.xml"] = Bytes(chartXml);

        using var imported = new MemoryStream(Pack(package));
        var loaded = PptxPackageReader.Read(imported);
        var editor = new EditingSession(loaded, new PresentationCommandBus(loaded));
        editor.SelectSlide(0);
        editor.Select(7);
        Assert.Equal("Second", loaded.Slides[0].Shapes.Single(s => s.Id == 7).Chart!.Series[0].Name);
        editor.SetChartValue(0, 0, 999);
        using var saved = new MemoryStream();
        if (duplicateIndex)
        {
            Assert.Throws<InvalidDataException>(() => PptxPackageWriter.Write(loaded, saved));
            return;
        }
        PptxPackageWriter.Write(loaded, saved);
        var savedPackage = Unpack(saved.ToArray());
        var workbook = Unpack(savedPackage["ppt/embeddings/chartWorkbook1.xlsx"]);
        var sheet = Xml(workbook["xl/worksheets/sheet1.xml"]);
        string? Value(string address) => (string?)sheet.Descendants(S + "c")
            .Single(c => (string?)c.Attribute("r") == address).Element(S + "v");
        Assert.Equal("10", Value("B2"));
        Assert.Equal("999", Value("C2"));
        Assert.Contains(Xml(savedPackage["ppt/charts/chart1.xml"]).Descendants(C + "f"),
            f => f.Value == "ChartData!$C$2:$C$3");
    }

    private static XDocument Xml(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return XDocument.Load(stream);
    }
    private static byte[] Bytes(XDocument doc) => Encoding.UTF8.GetBytes(doc.ToString(SaveOptions.DisableFormatting));

    private static Dictionary<string, byte[]> Unpack(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var parts = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            using var input = entry.Open();
            using var output = new MemoryStream();
            input.CopyTo(output);
            parts.Add(entry.FullName, output.ToArray());
        }
        return parts;
    }

    private static byte[] Pack(Dictionary<string, byte[]> parts)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, bytes) in parts)
            {
                using var output = zip.CreateEntry(name).Open();
                output.Write(bytes);
            }
        return stream.ToArray();
    }
}
