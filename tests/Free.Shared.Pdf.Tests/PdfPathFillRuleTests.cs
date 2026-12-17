using System.Text;
using Free.Shared.Pdf;
using FluentAssertions;

namespace Free.Shared.Pdf.Tests;

public sealed class PdfPathFillRuleTests
{
    [Theory]
    [InlineData(false, false, "f")]
    [InlineData(false, true, "B")]
    [InlineData(true, false, "f*")]
    [InlineData(true, true, "B*")]
    public void Write_UsesRequestedPathFillRule(bool evenOdd, bool stroke, string expectedOperator)
    {
        var contour = new PdfPathContour(new PdfPathPoint(10, 10),
            [PdfPathSegment.LineTo(new PdfPathPoint(40, 10)), PdfPathSegment.LineTo(new PdfPathPoint(20, 40))], true);
        var path = new PdfPath([contour], PdfColor.Black, stroke ? PdfColor.Black : null, 1, EvenOddFill: evenOdd);
        var document = new PdfContentDocument([new PdfContentPage(100, 100, [path])]);
        var text = Encoding.ASCII.GetString(PortablePdfWriter.WriteToBytes(document)).Replace("\r\n", "\n");
        text.Should().Contain("\nh\n" + expectedOperator + "\n");
    }
}
