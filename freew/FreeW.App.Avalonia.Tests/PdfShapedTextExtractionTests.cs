using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using SkiaSharp;
using UglyToad.PdfPig;

namespace FreeW.App.Avalonia.Tests;

public sealed class PdfShapedTextExtractionTests
{
    [Theory]
    [InlineData("office caf\u00e9", false)]
    [InlineData("\u05e9\u05b8\u05dc\u05d5\u05dd", true)]
    public void ShapingRetainsLogicalClusterOffsets(string text, bool rtl)
    {
        var face = SkiaTypefaceResolver.Resolve("DejaVu Sans", SKFontStyleWeight.Normal, SKFontStyleSlant.Upright);
        try
        {
            var clusters = SkiaTextClusterShaper.ShapeDirectional(text, face, 18, rtl);
            Assert.NotEmpty(clusters);
            foreach (var cluster in clusters)
            {
                Assert.InRange(cluster.TextOffset, 0, text.Length - 1);
                Assert.Equal(cluster.Text, text.Substring(cluster.TextOffset, cluster.Text.Length));
            }
            Assert.Equal(text, string.Concat(clusters.OrderBy(c => c.TextOffset).Select(c => c.Text)));
        }
        finally
        {
            if (!ReferenceEquals(face, SKTypeface.Default)) face.Dispose();
        }
    }

    [Theory]
    [InlineData("office caf\u00e9")]
    [InlineData("caf\u00e9 office")]
    public void PositionedTextCanBeExtractedFromTheWrittenPdf(string text)
    {
        const string family = "DejaVu Sans";
        var face = SkiaTypefaceResolver.Resolve(family, SKFontStyleWeight.Normal, SKFontStyleSlant.Upright);
        try
        {
            var clusters = SkiaTextClusterShaper.ShapeDirectional(text, face, 18, false);
            Assert.NotEmpty(clusters);
            var glyphs = new List<PdfGlyphPlacement>();
            double x = 0;
            foreach (var cluster in clusters)
            {
                foreach (var glyph in cluster.Glyphs)
                    glyphs.Add(glyph with { X = x / 18 + glyph.X, TextOffset = cluster.TextOffset });
                x += cluster.Width;
            }
            var op = new PdfText(30, 100, 18, PdfFontFace.Regular, PdfColor.Black, text, face.FamilyName)
            { Glyphs = glyphs };
            var document = new PdfContentDocument([new PdfContentPage(300, 150, [op])]);
            using var pdf = PdfDocument.Open(SkiaPdfWriter.WriteToBytes(document));
            var page = pdf.GetPage(1);
            var replacements = page.GetMarkedContents().Select(c => c.ActualText)
                .Where(t => !string.IsNullOrEmpty(t)).ToArray();
            var ligatures = clusters.Where(c => c.Text.Length > 1).Select(c => c.Text).ToArray();
            if (ligatures.Length == 0)
                Assert.Equal(text, page.Text);
            else
                foreach (var ligature in ligatures)
                    Assert.Contains(ligature, replacements);
        }
        finally
        {
            if (!ReferenceEquals(face, SKTypeface.Default)) face.Dispose();
        }
    }
}
