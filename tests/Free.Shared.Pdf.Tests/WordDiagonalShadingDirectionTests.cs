using System.Text;
using FluentAssertions;
using Free.Shared.Drawing;
using Free.Shared.Pdf.Skia;
using SkiaSharp;

namespace Free.Shared.Pdf.Tests;

public sealed class WordDiagonalShadingDirectionTests
{
    // Independent Word mask directions, in screen coordinates (Y increases downward).
    // MS-DOC Ipat maps ForeDiag to reverseDiagStripe and BackDiag to diagStripe;
    // the Microsoft RTF specification identifies ForeDiag as backslash and BackDiag as slash.
    // https://learn.microsoft.com/en-us/openspecs/office_file_formats/ms-doc/3f7d0bde-4e59-4395-a6d6-a1242c577e3f
    // https://latex2rtf.sourceforge.net/rtfspec_7.html (Paragraph Shading)
    // Native ECMA ST_Shd examples independently show the same handedness:
    // https://c-rex.net/samples/ooxml/e1/part4/OOXML_P4_DOCX_ST_Shd_topic_ID0ELVN3.html
    public static IEnumerable<object[]> Directions()
    {
        yield return ["diagStripe", false, 2d];
        yield return ["thinDiagStripe", false, 1d];
        yield return ["reverseDiagStripe", true, 2d];
        yield return ["thinReverseDiagStripe", true, 1d];
    }

    [Theory]
    [MemberData(nameof(Directions))]
    public void NativeRecipeMatchesThePublishedWordMaskDirection(string token, bool backslash, double width)
    {
        var line = WordShadingPatternFillPlanner.Plan(token).Primitives
            .OfType<DrawingMlPatternFillLine>().Should().ContainSingle().Which;
        var signedSlope = (line.End.X - line.Start.X) * (line.End.Y - line.Start.Y);
        (signedSlope > 0).Should().Be(backslash);
        line.StrokeWidth.Should().Be(width);
    }

    [Theory]
    [MemberData(nameof(Directions))]
    public void PortablePdfConvertsThePublishedMaskDirectionToItsUpwardYAxis(string token, bool backslash, double width)
    {
        var text = Encoding.Latin1.GetString(PortablePdfWriter.WriteToBytes(Document(token)));
        text.Should().Contain(backslash ? "0 8 m 8 0 l S" : "0 0 m 8 8 l S");
        text.Should().Contain(width.ToString(System.Globalization.CultureInfo.InvariantCulture) + " w");
        text.Should().Contain("/PatternType 1").And.Contain("/XStep 8").And.Contain("/YStep 8");
    }

    [Theory]
    [MemberData(nameof(Directions))]
    public void PublicSkiaRasterPaintsThePublishedMaskDirection(string token, bool backslash, double width)
    {
        using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(Document(token), 72).Single());
        bitmap.Should().NotBeNull();
        double Dark(int x, int y)
        {
            var pixel = bitmap.GetPixel(x, y);
            return 255 - (pixel.Red + pixel.Green + pixel.Blue) / 3d;
        }
        // Pixel centers along the two diagonals, away from clipped tile endpoints.
        // Compare integrated coverage, allowing antialiasing and the different stroke widths.
        var descending = Enumerable.Range(1, 6).Sum(x => Dark(x, x));
        var ascending = Enumerable.Range(1, 6).Sum(x => Dark(x, 7 - x));
        var expected = backslash ? descending : ascending;
        var other = backslash ? ascending : descending;
        expected.Should().BeGreaterThan(other + 300, $"{token} must follow the published Word mask, including its {width} unit stroke");
    }

    private static PdfContentDocument Document(string token) => new([
        new PdfContentPage(64, 64, [new PdfFillRectPattern(0, 0, 64, 64,
            new PdfPatternFill(PdfPatternKind.Dot, PdfColor.Black, new(255, 255, 255)) { WordPatternToken = token })])
    ]);
}
