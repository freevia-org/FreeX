extern alias ProductionAvalonia;

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using SkiaSharp;
using UglyToad.PdfPig;
using Xunit.Abstractions;
using SkiaPdfTextMeasurer = ProductionAvalonia::FreeX.App.Avalonia.Pdf.SkiaPdfTextMeasurer;

namespace FreeX.App.Avalonia.Tests;

public sealed class SkiaPdfTextMeasurerParityTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(11d)]
    [InlineData(18d)]
    [InlineData(11.375d)]
    public void MeasuredPrefixesMatchSavedScalarGlyphBaselineDistances(double sizePoints)
    {
        const string text = "12,34";
        // The extra glyph exposes the complete text's advance without using ink bounds or
        // measuring the PDF's final glyph. Digits/punctuation require no ligature shaping.
        const string probe = text + "|";
        const double x = 10, y = 60;
        var face = SkiaTypefaceResolver.Resolve(SKTypeface.Default.FamilyName,
            SKFontStyleWeight.Normal, SKFontStyleSlant.Upright);
        try
        {
            var family = face.FamilyName;
            family.Should().NotBeNullOrWhiteSpace();
            // Coverage only: neither these font settings nor SKFont measurement form the oracle.
            using var coverage = new SKFont(face, (float)sizePoints);
            coverage.GetGlyphs(probe).Should().HaveCount(probe.Length).And.NotContain((ushort)0,
                "the selected system face must cover every scalar without fallback");

            using var measurer = new SkiaPdfTextMeasurer();
            var measured = Enumerable.Range(1, text.Length)
                .Select(length => measurer.Measure(probe[..length], family, sizePoints, false, false).Width)
                .ToArray();
            var bytes = SkiaPdfWriter.WriteToBytes(new PdfContentDocument(
                [new(200, 100, [new PdfText(x, y, sizePoints, PdfFontFace.Regular,
                    PdfColor.Black, probe, family)])]));

            var evidenceDirectory = Environment.GetEnvironmentVariable("FREEX_PDF_MEASURER_PARITY_EVIDENCE_DIRECTORY");
            var stem = "prefix-parity-" + sizePoints.ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(evidenceDirectory))
            {
                if (!Path.IsPathFullyQualified(evidenceDirectory) || !Directory.Exists(evidenceDirectory))
                    throw new InvalidOperationException("Evidence requires an existing caller-owned absolute directory.");
                // Retain original bytes before parsing or any position/size assertions.
                File.WriteAllBytes(Path.Combine(evidenceDirectory, stem + ".pdf"), bytes);
            }

            using var pdf = PdfDocument.Open(bytes);
            var page = pdf.GetPage(1);
            var letters = page.Letters.ToArray();
            var report = JsonSerializer.Serialize(new
            {
                sizePoints, family, sourceStyle = face.FontStyle.ToString(),
                pdfSha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
                reader = typeof(PdfDocument).Assembly.FullName,
                measuredPrefixWidths = measured,
                savedText = string.Concat(letters.Select(letter => letter.Value)),
                savedGlyphs = letters.Select(letter => new
                {
                    letter.Value, letter.FontName, letter.PointSize,
                    x = letter.StartBaseLine.X, y = letter.StartBaseLine.Y,
                }).ToArray(),
            });
            output.WriteLine("PDF_MEASURER_PARITY " + report);
            if (!string.IsNullOrEmpty(evidenceDirectory))
                File.WriteAllText(Path.Combine(evidenceDirectory, stem + ".json"), report);

            pdf.NumberOfPages.Should().Be(1);
            string.Concat(letters.Select(letter => letter.Value)).Should().Be(probe);
            letters.Should().HaveCount(probe.Length);
            letters.Select(letter => letter.FontName).Distinct().Should().ContainSingle(
                "the covered probe must stay in one resolved system face");
            letters[0].StartBaseLine.X.Should().BeApproximately(x, 0.03);
            foreach (var letter in letters)
            {
                letter.PointSize.Should().BeApproximately(sizePoints, 0.01);
                letter.StartBaseLine.Y.Should().BeApproximately(y, 0.03);
            }
            for (var length = 1; length <= text.Length; length++)
            {
                var savedAdvance = letters[length].StartBaseLine.X - letters[0].StartBaseLine.X;
                measured[length - 1].Should().BeGreaterThan(0);
                savedAdvance.Should().BeApproximately(measured[length - 1], 0.03,
                    $"public FreeX measurement of prefix '{text[..length]}' must match its saved PDF advance at {sizePoints}pt");
            }
        }
        finally
        {
            if (!ReferenceEquals(face, SKTypeface.Default)) face.Dispose();
        }
    }
}
