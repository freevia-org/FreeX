using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace FreeP.RenderCompare;

// Slide coordinates are points on the 960 x 540 point template. Reference PNGs
// are exported separately by PowerPoint; these generated decks are not exports.
internal static class ChartReferenceFixtures
{
    internal sealed record Fixture(string File, string Title, int X, int Y, int Width, int Height,
        string Kind, string[] Categories, (string Name, double[] Values)[] Series)
    {
        internal int[] RegionAt(int width, int height) =>
            [Scale(X, width, 960), Scale(Y, height, 540), Scale(Width, width, 960), Scale(Height, height, 540)];

        private static int Scale(int value, int size, int basis)
        {
            if (size <= 0 || (long)value * size % basis != 0)
                throw new ArgumentException("Export size must map fixture bounds to whole pixels.");
            return checked((int)((long)value * size / basis));
        }
    }

    internal static Fixture[] Definitions() =>
    [
        Surface("surface-wide.pptx", "Surface 3D - wide", 60, 840),
        Surface("surface-narrow.pptx", "Surface 3D - narrow", 180, 600),
        new("radar-labeled.pptx", "Radar - labeled series", 120, 54, 720, 450, "radar",
            ["Speed", "Power", "Agility", "Stamina", "Technique"],
            [("Alpha", [80, 60, 90, 70, 50]), ("Beta", [50, 80, 60, 90, 75]), ("Gamma", [65, 55, 75, 60, 85])])
    ];

    private static Fixture Surface(string file, string title, int x, int width) =>
        new(file, title, x, 54, width, 450, "surface", ["West", "Center", "East"],
            [("North", [0, 0, 0]), ("Middle", [0, 40, 0]), ("South", [0, 0, 0])]);

    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";

    internal static void Generate(string corpusDirectory, string outputDirectory)
    {
        var surfaceTemplate = Path.Combine(corpusDirectory, "27-chart-surface3d-4x4.pptx");
        var radarTemplate = Path.Combine(corpusDirectory, "18-chart-types.pptx");
        using var radar = ZipFile.OpenRead(radarTemplate);
        var radarChart = ReadXml(radar, "ppt/charts/chart3.xml");
        Directory.CreateDirectory(outputDirectory);
        foreach (var fixture in Definitions())
        {
            using var template = ZipFile.OpenRead(surfaceTemplate);
            var chart = fixture.Kind == "surface" ? ReadXml(template, "ppt/charts/chart1.xml") : new XDocument(radarChart);
            ConfigureChart(chart, fixture);
            var slide = ReadXml(template, "ppt/slides/slide1.xml");
            slide.Descendants(A + "t").Single().Value = fixture.Title;
            var frame = slide.Descendants(P + "graphicFrame").Single().Element(P + "xfrm")!;
            frame.Element(A + "off")!.SetAttributeValue("x", fixture.X * 12700);
            frame.Element(A + "off")!.SetAttributeValue("y", fixture.Y * 12700);
            frame.Element(A + "ext")!.SetAttributeValue("cx", fixture.Width * 12700);
            frame.Element(A + "ext")!.SetAttributeValue("cy", fixture.Height * 12700);
            var types = ReadXml(template, "[Content_Types].xml");
            types.Root!.Elements(Ct + "Override").Where(e => ((string?)e.Attribute("PartName"))?.Contains("/embeddings/") == true).Remove();
            var rootRels = ReadXml(template, "_rels/.rels");
            rootRels.Root!.Elements(Rel + "Relationship").Where(e => ((string?)e.Attribute("Type"))?.EndsWith("/thumbnail", StringComparison.Ordinal) == true).Remove();
            var destination = Path.Combine(outputDirectory, fixture.File);
            using var output = ZipFile.Open(destination, ZipArchiveMode.Create);
            foreach (var entry in template.Entries)
            {
                // Literal chart data needs no embedded workbook or externalData relationship.
                if (entry.FullName.StartsWith("ppt/embeddings/", StringComparison.Ordinal) ||
                    entry.FullName == "ppt/charts/_rels/chart1.xml.rels" || entry.FullName == "docProps/thumbnail.jpeg") continue;
                var target = output.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                target.LastWriteTime = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var stream = target.Open();
                var replacement = entry.FullName switch
                {
                    "ppt/charts/chart1.xml" => chart,
                    "ppt/slides/slide1.xml" => slide,
                    "[Content_Types].xml" => types,
                    "_rels/.rels" => rootRels,
                    _ => null
                };
                if (replacement is not null) replacement.Save(stream, SaveOptions.DisableFormatting);
                else { using var source = entry.Open(); source.CopyTo(stream); }
            }
        }
        var manifest = Definitions().Select(f => new { f.File, f.Title, f.Kind, Region1280x720 = f.RegionAt(1280, 720) });
        File.WriteAllText(Path.Combine(outputDirectory, "generated-fixtures.json"),
            JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static XDocument ReadXml(ZipArchive zip, string name)
    {
        using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException($"Missing template part {name}")).Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        return XDocument.Load(reader);
    }

    private static void ConfigureChart(XDocument doc, Fixture fixture)
    {
        doc.Descendants(C + "externalData").Remove();
        var plot = doc.Descendants(C + "plotArea").Single();
        var chart = plot.Elements().Single(e => e.Name == C + "surface3DChart" || e.Name == C + "radarChart");
        var oldSeries = chart.Elements(C + "ser").ToArray();
        var anchor = oldSeries[0];
        for (int i = 0; i < fixture.Series.Length; i++)
        {
            var (name, values) = fixture.Series[i];
            var series = new XElement(C + "ser", new XElement(C + "idx", new XAttribute("val", i)),
                new XElement(C + "order", new XAttribute("val", i)), new XElement(C + "tx", new XElement(C + "v", name)));
            if (fixture.Kind == "radar") series.Add(new XElement(C + "marker", new XElement(C + "symbol", new XAttribute("val", "circle"))));
            series.Add(new XElement(C + "cat", Literal(false, fixture.Categories)),
                new XElement(C + "val", Literal(true, values.Select(v => v.ToString(CultureInfo.InvariantCulture)).ToArray())));
            anchor.AddBeforeSelf(series);
        }
        foreach (var series in oldSeries) series.Remove();
        if (fixture.Kind == "radar")
        {
            chart.Element(C + "dLbls")!.Element(C + "showVal")!.SetAttributeValue("val", 1);
            var axis = plot.Element(C + "valAx")!;
            axis.Element(C + "scaling")!.Add(new XElement(C + "max", new XAttribute("val", 100)),
                new XElement(C + "min", new XAttribute("val", 0)));
        }
        else
        {
            var axis = plot.Element(C + "valAx")!;
            axis.Element(C + "scaling")!.Add(new XElement(C + "max", new XAttribute("val", 40)),
                new XElement(C + "min", new XAttribute("val", 0)));
        }
    }

    private static XElement Literal(bool numeric, string[] values) =>
        new(C + (numeric ? "numLit" : "strLit"),
            numeric ? new XElement(C + "formatCode", "General") : null,
            new XElement(C + "ptCount", new XAttribute("val", values.Length)),
            values.Select((v, i) => new XElement(C + "pt", new XAttribute("idx", i), new XElement(C + "v", v))));
}
