using System.Globalization;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace FreeW.Core.IO.Tests;

public sealed class PdfActualTextLineBoundaryTests
{
    [Theory]
    [InlineData("alpha ", "beta", "alpha beta")]
    [InlineData("alpha", " beta", "alpha beta")]
    [InlineData("alpha ", " beta", "alpha  beta")]
    [InlineData("alpha", "beta", "alpha beta")]
    public void Load_SiblingActualTextLinesPreserveAuthoredBoundarySpacesWithoutAnotherSeparator(
        string firstText, string secondText, string expected)
    {
        var bytes = BuildPdf("BT /F1 12 Tf\n"
            + "1 0 0 1 72 720 Tm\n" + ActualText(firstText, "(A) Tj\n")
            + "1 0 0 1 72 708 Tm\n" + ActualText(secondText, "(B) Tj\n") + "ET\n");
        using (var pdf = PdfDocument.Open(bytes))
        {
            var page = pdf.GetPage(1);
            AssertTwoPhysicalLines(page);
            var owners = page.GetMarkedContents().ToArray();
            Assert.Equal(2, owners.Length);
            Assert.Equal(firstText, owners[0].ActualText);
            Assert.Equal(secondText, owners[1].ActualText);
            Assert.Equal("A", Assert.Single(owners[0].Letters).Value);
            Assert.Equal("B", Assert.Single(owners[1].Letters).Value);
        }

        using var stream = new MemoryStream(bytes);
        var document = new PdfFileAdapter().Load(stream);

        // Assert grouping separately: a pagination/paragraph split is not the whitespace regression.
        var paragraph = Assert.Single(document.Blocks.OfType<Paragraph>());
        Assert.Equal(expected, paragraph.PlainText);
    }

    [Theory]
    [InlineData("alpha\u00a0", "beta", "alpha\u00a0beta")]
    [InlineData("alpha", "\u00a0beta", "alpha\u00a0beta")]
    [InlineData("alpha\u2003", "beta", "alpha\u2003beta")]
    [InlineData("alpha", "\u2003beta", "alpha\u2003beta")]
    [InlineData("alpha\u00a0", "\u2003beta", "alpha\u00a0\u2003beta")]
    public void Load_UnicodeAuthoredBoundaryWhitespaceKeepsExactCodepoints(
        string firstText, string secondText, string expected) =>
        Load_SiblingActualTextLinesPreserveAuthoredBoundarySpacesWithoutAnotherSeparator(
            firstText, secondText, expected);

    [Fact]
    public void Load_UnmarkedLeadingWhitespaceKeepsInferredSeparatorAfterAnEarlierReplacement() =>
        AssertMixedLines(ActualText("alpha", "(A) Tj\n"), "( B) Tj\n", "A", " B", "alpha  B");

    [Fact]
    public void Load_UnmarkedLeadingWhitespaceIsNotAuthoredBecauseALaterGlyphIsMarked() =>
        AssertMixedLines("(A) Tj\n", "( ) Tj\n" + ActualText("beta", "(B) Tj\n"), "A", " B", "A  beta");

    [Fact]
    public void Load_UnmarkedTrailingWhitespaceAfterReplacementKeepsExistingTrimming() =>
        AssertMixedLines(ActualText("alpha", "(A) Tj\n") + "( ) Tj\n",
            ActualText("beta", "(B) Tj\n"), "A ", "B", "alpha beta");

    [Fact]
    public void Load_TrimmingUnmarkedWhitespaceExposesTheAuthoredTrailingBoundary() =>
        AssertMixedLines(ActualText("alpha ", "(A) Tj\n") + "( ) Tj\n",
            ActualText("beta", "(B) Tj\n"), "A ", "B", "alpha beta");

    private static void AssertMixedLines(
        string firstOperations, string secondOperations, string firstPhysical, string secondPhysical, string expected)
    {
        var bytes = BuildPdf("BT /F1 12 Tf\n1 0 0 1 72 720 Tm\n" + firstOperations
            + "1 0 0 1 72 708 Tm\n" + secondOperations + "ET\n");
        using (var pdf = PdfDocument.Open(bytes))
        {
            var page = pdf.GetPage(1);
            AssertTwoPhysicalLines(page);
            AssertPhysicalLineText(page, 720, firstPhysical);
            AssertPhysicalLineText(page, 708, secondPhysical);
        }

        using var stream = new MemoryStream(bytes);
        var document = new PdfFileAdapter().Load(stream);
        Assert.Equal(expected, Assert.Single(document.Blocks.OfType<Paragraph>()).PlainText);
    }

    [Theory]
    [InlineData("A", "B", "A B")]
    [InlineData("A ", "B", "A B")]
    [InlineData("A", " B", "A  B")]
    [InlineData("A ", " B", "A  B")]
    public void Load_UnmarkedLinesKeepExistingTrimmingAndInferredSeparator(
        string firstText, string secondText, string expected)
    {
        var bytes = BuildPdf("BT /F1 12 Tf\n1 0 0 1 72 720 Tm\n(" + firstText
            + ") Tj\n1 0 0 1 72 708 Tm\n(" + secondText + ") Tj\nET\n");
        using (var pdf = PdfDocument.Open(bytes))
        {
            var page = pdf.GetPage(1);
            AssertTwoPhysicalLines(page);
            Assert.Empty(page.GetMarkedContents());
            AssertPhysicalLineText(page, 720, firstText);
            AssertPhysicalLineText(page, 708, secondText);
        }

        using var stream = new MemoryStream(bytes);
        var document = new PdfFileAdapter().Load(stream);

        Assert.Equal(expected, Assert.Single(document.Blocks.OfType<Paragraph>()).PlainText);
    }

    [Fact]
    public void Load_OneActualTextOwnerAcrossPhysicalLinesEmitsLogicalTextOnlyOnce()
    {
        var bytes = BuildPdf("BT /F1 12 Tf\n" + ActualText("alpha beta",
            "1 0 0 1 72 720 Tm\n(A) Tj\n1 0 0 1 72 708 Tm\n(B) Tj\n") + "ET\n");
        using (var pdf = PdfDocument.Open(bytes))
        {
            var page = pdf.GetPage(1);
            AssertTwoPhysicalLines(page);
            var owner = Assert.Single(page.GetMarkedContents());
            Assert.Equal("alpha beta", owner.ActualText);
            Assert.Equal(new[] { "A", "B" }, owner.Letters.Select(letter => letter.Value));
        }

        using var stream = new MemoryStream(bytes);
        var document = new PdfFileAdapter().Load(stream);

        Assert.Equal("alpha beta", Assert.Single(document.Blocks.OfType<Paragraph>()).PlainText);
    }

    private static void AssertPhysicalLineText(Page page, double baseline, string expected) =>
        Assert.Equal(expected, string.Concat(page.Letters.Where(letter => letter.StartBaseLine.Y == baseline)
            .Select(letter => letter.Value)));

    private static void AssertTwoPhysicalLines(Page page)
    {
        // Base14 glyphs at a fixed size: two distinct visual baselines, one ordinary line advance apart.
        // Neither the fixture nor the oracle depends on a font installed on the test machine.
        Assert.Equal(new[] { 720d, 708d }, page.Letters.Select(letter => letter.StartBaseLine.Y)
            .Distinct().OrderByDescending(y => y));
        Assert.All(page.Letters, letter => Assert.Equal(12d, letter.PointSize));
        Assert.Equal(new[] { "A", "B" }, page.Letters.Where(letter => !string.IsNullOrWhiteSpace(letter.Value))
            .Select(letter => letter.Value));
    }

    private static string ActualText(string text, string operations) =>
        "/Span << /ActualText <FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text))
        + "> >> BDC\n" + operations + "EMC\n";

    private static byte[] BuildPdf(string content)
    {
        // Standard uncompressed PDF with no Info dictionary, external resources or personal metadata.
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] "
                + "/Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Length " + Encoding.ASCII.GetByteCount(content).ToString(CultureInfo.InvariantCulture)
                + " >>\nstream\n" + content + "endstream",
        ];
        using var output = new MemoryStream();
        WriteAscii(output, "%PDF-1.7\n");
        var offsets = new List<long> { 0 };
        for (var index = 0; index < objects.Length; index++)
        {
            offsets.Add(output.Position);
            WriteAscii(output, (index + 1).ToString(CultureInfo.InvariantCulture)
                + " 0 obj\n" + objects[index] + "\nendobj\n");
        }
        var xref = output.Position;
        var size = (objects.Length + 1).ToString(CultureInfo.InvariantCulture);
        WriteAscii(output, "xref\n0 " + size + "\n0000000000 65535 f \n");
        foreach (var offset in offsets.Skip(1))
            WriteAscii(output, offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        WriteAscii(output, "trailer\n<< /Size " + size + " /Root 1 0 R >>\nstartxref\n"
            + xref.ToString(CultureInfo.InvariantCulture) + "\n%%EOF\n");
        return output.ToArray();
    }

    private static void WriteAscii(Stream stream, string text) =>
        stream.Write(Encoding.ASCII.GetBytes(text));
}
