using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using FluentAssertions;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using Free.Shared.Xps;
using SkiaSharp;

namespace Free.Shared.Pdf.Tests;

public sealed class PdfGradientOpacityTests
{
    [Fact]
    public void GradientOpacitySurvivesNormalizationAndPortableExport()
    {
        var gradient = new PdfLinearGradient(10, 40, 90, 40,
        [
            new PdfGradientStop(0.2, PdfColor.Black) { Opacity = 0 },
            new PdfGradientStop(0.8, PdfColor.Black) { Opacity = 1 }
        ]);
        PdfRenderGeometry.TryNormalizeGradient(gradient, out var stops).Should().BeTrue();
        stops.Select(stop => stop.Opacity).Should().Equal(0, 0, 1, 1);
        var document = new PdfContentDocument([new PdfContentPage(100, 80,
            [new PdfFillRectLinearGradient(10, 10, 80, 60, gradient, PdfColor.Black)])]);
        var bytes = PortablePdfWriter.WriteToBytes(document);
        var text = Encoding.ASCII.GetString(bytes);
        text.Should().Contain("/SMask << /S /Luminosity /G ");
        text.Should().Contain("/CS /DeviceGray");
        using var xps = new ZipArchive(new MemoryStream(PortableXpsWriter.WriteToBytes(document)));
        using var page = new StreamReader(xps.Entries.Single(entry => entry.FullName.EndsWith(".fpage", StringComparison.OrdinalIgnoreCase)).Open());
        var markup = page.ReadToEnd();
        markup.Should().Contain("#00000000");
        markup.Should().Contain("#000000");
        using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(document, dpi: 72).Single());
        bitmap.GetPixel(20, 40).Red.Should().BeGreaterThan(bitmap.GetPixel(80, 40).Red);

        // Optional independent PDF renderer check when Poppler is installed.
        var rasterizer = Environment.GetEnvironmentVariable("PDF_TEST_RASTERIZER");
        if (string.IsNullOrEmpty(rasterizer)) return;
        var directory = Directory.CreateTempSubdirectory("pdf-gradient-");
        try
        {
            var input = Path.Combine(directory.FullName, "input.pdf");
            var output = Path.Combine(directory.FullName, "page");
            File.WriteAllBytes(input, bytes);
            var start = new ProcessStartInfo(rasterizer) { UseShellExecute = false, RedirectStandardError = true };
            foreach (var argument in new[] { "-png", "-singlefile", "-r", "72", input, output })
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            process.ExitCode.Should().Be(0, error);
            using var portable = SKBitmap.Decode(output + ".png");
            portable.GetPixel(20, 40).Red.Should().BeGreaterThan(portable.GetPixel(80, 40).Red);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
