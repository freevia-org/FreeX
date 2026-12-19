using System.Text;
using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using Free.Shared.Xps;
using Xunit;

namespace Free.Shared.Pdf.Tests;

public sealed class RadialGradientTests
{
    private static readonly PdfColor Red = new(255, 0, 0);
    private static readonly PdfColor Blue = new(0, 0, 255);
    private static readonly PdfRadialGradient Gradient = new(30, 40, 20, 10, [new(0, Red), new(1, Blue)]);

    [Fact]
    public void WritersPreserveEllipticalGeometry()
    {
        var page = new PdfContentPage(100, 80, [new PdfFillRectRadialGradient(10, 20, 60, 40, Gradient, Red)]);
        var document = new PdfContentDocument([page]);
        var pdf = Encoding.ASCII.GetString(PortablePdfWriter.WriteToBytes(document));
        pdf.Should().Contain("/ShadingType 3").And.Contain("/Matrix [20 0 0 10 30 40]");
        pdf.Should().Contain("/Coords [0 0 0 0 0 1]").And.Contain("/Pattern cs");
        SkiaPdfWriter.WriteToBytes(document).Should().NotBeEmpty();
        var mapped = PdfContentPagePlacement.MapOps(page, 0, 0, 200, 160, 160)
            .OfType<PdfFillRectRadialGradient>().Should().ContainSingle().Subject;
        mapped.Gradient.Should().Be(new PdfRadialGradient(60, 80, 40, 20, Gradient.Stops));
    }

    [Fact]
    public void XpsWritesAbsoluteRadialBrush()
    {
        var page = new PdfContentPage(100, 80, [new PdfFillRectRadialGradient(10, 20, 60, 40, Gradient, Red)]);
        using var archive = new ZipArchive(new MemoryStream(PortableXpsWriter.WriteToBytes(new PdfContentDocument([page]))));
        using var stream = archive.GetEntry("Documents/1/Pages/1.fpage")!.Open();
        var brush = XDocument.Load(stream).Descendants().Single(e => e.Name.LocalName == "RadialGradientBrush");
        ((string?)brush.Attribute("Center")).Should().Be("30,40");
        ((string?)brush.Attribute("RadiusX")).Should().Be("20");
        ((string?)brush.Attribute("RadiusY")).Should().Be("10");
        brush.Descendants().Count(e => e.Name.LocalName == "GradientStop").Should().Be(2);
    }

    [Fact]
    public void InvalidRadiusFallsBackToSolid()
    {
        var page = new PdfContentPage(100, 80,
            [new PdfFillRectRadialGradient(10, 20, 60, 40, Gradient with { RadiusX = 0 }, Red)]);
        var pdf = Encoding.ASCII.GetString(PortablePdfWriter.WriteToBytes(new PdfContentDocument([page])));
        pdf.Should().NotContain("/ShadingType 3").And.Contain("1 0 0 rg");
    }
}
