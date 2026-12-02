using System.Globalization;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace FreeW.Core.IO.Tests;

public sealed class PdfActualTextHorizontalGapTests
{
    [Theory]
    [InlineData("alpha ", "beta", "alpha beta")]
    [InlineData("alpha", " beta", "alpha beta")]
    [InlineData("alpha ", " beta", "alpha  beta")]
    [InlineData("alpha", "beta", "alpha beta")]
    public void Load_SiblingActualTextAtMeasuredWordGapPreservesAuthoredSpacesWithoutAnotherSeparator(
        string firstText, string secondText, string expected)
    {
        var bytes = BuildPdf("BT /F1 12 Tf\n1 0 0 1 72 720 Tm\n"
            + ActualText(firstText, "(A) Tj\n")
            + "1 0 0 1 132 720 Tm\n" + ActualText(secondText, "(B) Tj\n") + "ET\n");
        using (var pdf = PdfDocument.Open(bytes))
        {
            var page = pdf.GetPage(1);
            AssertMeasuredSameLineGap(page);
            var owners = page.GetMarkedContents().ToArray();
            Assert.Equal(2, owners.Length);
            Assert.Equal(firstText, owners[0].ActualText);
            Assert.Equal(secondText, owners[1].ActualText);
            Assert.Same(page.Letters[0], Assert.Single(owners[0].Letters));
            Assert.Same(page.Letters[1], Assert.Single(owners[1].Letters));
        }

        using var stream = new MemoryStream(bytes);
        var document = new PdfFileAdapter().Load(stream);

        // Grouping is asserted before spacing so a misplaced glyph cannot masquerade as this defect.
        var paragraph = Assert.Single(document.Blocks.OfType<Paragraph>());
        Assert.Equal(expected, paragraph.PlainText);
    }

    [Theory]
    [InlineData("alpha\u00a0", "beta", "alpha\u00a0beta")]
    [InlineData("alpha", "\u00a0beta", "alpha\u00a0beta")]
    [InlineData("alpha\u2003", "beta", "alpha\u2003beta")]
    [InlineData("alpha", "\u2003beta", "alpha\u2003beta")]
    [InlineData("alpha\u00a0", "\u2003beta", "alpha\u00a0\u2003beta")]
    public void Load_UnicodeAuthoredGapWhitespaceKeepsExactCodepoints(
        string firstText, string secondText, string expected) =>
        Load_SiblingActualTextAtMeasuredWordGapPreservesAuthoredSpacesWithoutAnotherSeparator(
            firstText, secondText, expected);

    [Fact]
    public void Load_InternalReplacementDoesNotSuppressGapAfterAnUnmarkedSuffix() =>
        AssertMixedGap(ActualText("alpha ", "(A) Tj\n") + "(C) Tj\n", "(B) Tj\n",
            "AC", "B", "alpha C B");

    [Fact]
    public void Load_LaterReplacementDoesNotSuppressGapBeforeAnUnmarkedPrefix() =>
        AssertMixedGap("(A) Tj\n", "(C) Tj\n" + ActualText(" beta", "(B) Tj\n"),
            "A", "CB", "A C beta");

    [Fact]
    public void Load_UnmarkedPhysicalSuffixSpaceKeepsLegacyGapAfterAnEarlierReplacement() =>
        AssertMixedGap(ActualText("alpha ", "(A) Tj\n") + "( ) Tj\n", "(B) Tj\n",
            "A ", "B", "alpha   B");

    [Fact]
    public void Load_UnmarkedPhysicalPrefixSpaceKeepsLegacyGapBeforeALaterReplacement() =>
        AssertMixedGap(ActualText("alpha", "(A) Tj\n"), "( ) Tj\n" + ActualText("beta", "(B) Tj\n"),
            "A", " B", "alpha  beta");

    private static void AssertMixedGap(
        string firstOperations, string secondOperations, string firstPhysical, string secondPhysical, string expected)
    {
        var bytes = BuildPdf("BT /F1 12 Tf\n1 0 0 1 72 720 Tm\n" + firstOperations
            + "1 0 0 1 132 720 Tm\n" + secondOperations + "ET\n");
        using (var pdf = PdfDocument.Open(bytes))
            AssertPhysicalClusters(pdf.GetPage(1), firstPhysical, secondPhysical);

        using var stream = new MemoryStream(bytes);
        var document = new PdfFileAdapter().Load(stream);
        Assert.Equal(expected, Assert.Single(document.Blocks.OfType<Paragraph>()).PlainText);
    }

    [Theory]
    [InlineData("A", "B", "A B")]
    [InlineData("A ", "B", "A  B")]
    [InlineData("A", " B", "A  B")]
    [InlineData("A ", " B", "A   B")]
    public void Load_UnmarkedMeasuredGapKeepsExistingInferredWordSpace(
        string firstText, string secondText, string expected)
    {
        var bytes = BuildPdf("BT /F1 12 Tf\n1 0 0 1 72 720 Tm\n(" + firstText + ") Tj\n"
            + "1 0 0 1 132 720 Tm\n(" + secondText + ") Tj\nET\n");
        using (var pdf = PdfDocument.Open(bytes))
        {
            var page = pdf.GetPage(1);
            AssertPhysicalClusters(page, firstText, secondText);
            Assert.Empty(page.GetMarkedContents());
        }

        using var stream = new MemoryStream(bytes);
        var document = new PdfFileAdapter().Load(stream);

        Assert.Equal(expected, Assert.Single(document.Blocks.OfType<Paragraph>()).PlainText);
    }

    [Fact]
    public void Load_OneActualTextOwnerAtMeasuredGapEmitsLogicalTextOnlyOnce()
    {
        var bytes = BuildPdf("BT /F1 12 Tf\n" + ActualText("alpha beta",
            "1 0 0 1 72 720 Tm\n(A) Tj\n1 0 0 1 132 720 Tm\n(B) Tj\n") + "ET\n");
        using (var pdf = PdfDocument.Open(bytes))
        {
            var page = pdf.GetPage(1);
            AssertMeasuredSameLineGap(page);
            var owner = Assert.Single(page.GetMarkedContents());
            Assert.Equal("alpha beta", owner.ActualText);
            Assert.Equal(new[] { "A", "B" }, owner.Letters.Select(letter => letter.Value));
        }

        using var stream = new MemoryStream(bytes);
        var document = new PdfFileAdapter().Load(stream);

        Assert.Equal("alpha beta", Assert.Single(document.Blocks.OfType<Paragraph>()).PlainText);
    }

    private static void AssertPhysicalClusters(Page page, string firstText, string secondText)
    {
        var first = page.Letters.Where(letter => letter.StartBaseLine.X < 100).ToArray();
        var second = page.Letters.Where(letter => letter.StartBaseLine.X >= 100).ToArray();
        Assert.Equal(firstText, string.Concat(first.Select(letter => letter.Value)));
        Assert.Equal(secondText, string.Concat(second.Select(letter => letter.Value)));
        Assert.Equal(72d, first[0].StartBaseLine.X);
        Assert.Equal(132d, second[0].StartBaseLine.X);
        Assert.All(page.Letters, letter =>
        {
            Assert.Equal(720d, letter.StartBaseLine.Y);
            Assert.Equal(12d, letter.PointSize);
        });
        Assert.True(second.Min(letter => letter.GlyphRectangle.Left)
            - first.Max(letter => letter.GlyphRectangle.Right) > 12d);
    }

    private static void AssertMeasuredSameLineGap(Page page)
    {
        Assert.Equal(new[] { "A", "B" }, page.Letters.Select(letter => letter.Value));
        Assert.All(page.Letters, letter =>
        {
            Assert.Equal(720d, letter.StartBaseLine.Y);
            Assert.Equal(12d, letter.PointSize);
        });
        Assert.Equal(72d, page.Letters[0].StartBaseLine.X);
        Assert.Equal(132d, page.Letters[1].StartBaseLine.X);
        var physicalGap = page.Letters[1].GlyphRectangle.Left - page.Letters[0].GlyphRectangle.Right;
        Assert.True(physicalGap > page.Letters.Max(letter => letter.PointSize),
            "The independently positioned physical glyphs must be separated by more than a full font size.");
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
