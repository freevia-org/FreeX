using System.IO.Compression;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Free.ToolsShared;

namespace FreeP.RenderCompare.Tests;

public sealed class ChartReferenceFixturesTests
{
    [Fact]
    public void GeneratedDecksHaveControlledDataFramesAndNoStaleWorkbook()
    {
        using var temp = new TestTemporaryDirectory("freep-chart-reference-");
        var root = RepositoryRootLocator.Find(AppContext.BaseDirectory, "FreeX.slnx")!;
        ChartReferenceFixtures.Generate(Path.Combine(root, "tools", "FreeP.RenderCompare", "corpus"), temp.Path);
        XNamespace c = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XNamespace p = "http://schemas.openxmlformats.org/presentationml/2006/main";
        foreach (var fixture in ChartReferenceFixtures.Definitions())
        {
            using var zip = ZipFile.OpenRead(Path.Combine(temp.Path, fixture.File));
            using var chartStream = zip.GetEntry("ppt/charts/chart1.xml")!.Open();
            var chart = XDocument.Load(chartStream);
            chart.Descendants(c + (fixture.Kind == "surface" ? "surface3DChart" : "radarChart")).Should().ContainSingle();
            var series = chart.Descendants(c + "ser").ToArray();
            series.Should().HaveCount(3);
            for (int i = 0; i < series.Length; i++)
            {
                series[i].Element(c + "tx")!.Value.Should().Be(fixture.Series[i].Name);
                series[i].Element(c + "val")!.Descendants(c + "pt").Should().HaveCount(fixture.Categories.Length);
            }
            chart.Descendants(c + "externalData").Should().BeEmpty();
            zip.Entries.Should().NotContain(e => e.FullName.StartsWith("ppt/embeddings/"));
            using var slideStream = zip.GetEntry("ppt/slides/slide1.xml")!.Open();
            var frame = XDocument.Load(slideStream).Descendants(p + "graphicFrame").Single().Element(p + "xfrm")!;
            ((int)frame.Element(a + "ext")!.Attribute("cx")!).Should().Be(fixture.Width * 12700);
            fixture.RegionAt(1280, 720).Should().Equal(fixture.X * 4 / 3, 72, fixture.Width * 4 / 3, 600);
        }
        File.Exists(Path.Combine(temp.Path, "generated-fixtures.json")).Should().BeTrue();
    }

    [Fact]
    public void RegionDiffExcludesOutsidePixelsAndRejectsInvalidBounds()
    {
        using var temp = new TestTemporaryDirectory("freep-region-diff-");
        var a = Path.Combine(temp.Path, "a.png");
        var b = Path.Combine(temp.Path, "b.png");
        WritePixelImage(a, false);
        WritePixelImage(b, true);
        ImageDiff.Compare(a, b).MeanChannelDiffPercent.Should().BeGreaterThan(0);
        ImageDiff.Compare(a, b, region: new Int32Rect(1, 1, 2, 2)).MeanChannelDiffPercent.Should().Be(0);
        ImageDiff.Compare(a, b, region: new Int32Rect(0, 0, 1, 1)).MeanChannelDiffPercent.Should().BeGreaterThan(0);
        var invalid = () => ImageDiff.Compare(a, b, region: new Int32Rect(3, 3, 2, 2));
        invalid.Should().Throw<ArgumentException>();
    }

    private static void WritePixelImage(string path, bool changed)
    {
        var pixels = Enumerable.Repeat((byte)255, 4 * 4 * 4).ToArray();
        if (changed) pixels[0] = pixels[1] = pixels[2] = 0;
        var bitmap = BitmapSource.Create(4, 4, 96, 96, PixelFormats.Bgra32, null, pixels, 16);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
