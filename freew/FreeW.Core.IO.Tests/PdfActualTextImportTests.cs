using System.Globalization;
using System.IO;
using System.Text;
using UglyToad.PdfPig;

namespace FreeW.Core.IO.Tests;

public sealed class PdfActualTextImportTests
{
    [Fact]
    public void Load_ActualTextPreservesOriginalCombiningSequenceAndUnmarkedNeighbors()
    {
        var bytes = BuildPdf(useActualText: true);

        // Check the independently authored PDF before exercising FreeW's importer:
        // the font encoding supplies NFC, while standard replacement text supplies NFD.
        using (var pdf = PdfDocument.Open(bytes))
        {
            var page = pdf.GetPage(1);
            var span = Assert.Single(page.GetMarkedContents());
            Assert.Equal("e\u0301", span.ActualText);
            Assert.Equal("\u00e9", Assert.Single(span.Letters).Value);
            Assert.Equal("before \u00e9 after", page.Text);
        }

        using var stream = new MemoryStream(bytes);
        var document = new PdfFileAdapter().Load(stream);

        var paragraph = Assert.Single(document.Blocks.OfType<Paragraph>());
        Assert.Equal("before e\u0301 after", paragraph.PlainText);
    }

    [Fact]
    public void Load_UnmarkedWinAnsiTextPreservesOriginalText()
    {
        using var stream = new MemoryStream(BuildPdf(useActualText: false));

        var document = new PdfFileAdapter().Load(stream);

        var paragraph = Assert.Single(document.Blocks.OfType<Paragraph>());
        Assert.Equal("before \u00e9 after", paragraph.PlainText);
    }

    private static byte[] BuildPdf(bool useActualText)
    {
        // No metadata, embedded fonts, writer-specific conventions, or binary fixtures.
        // E9 is e-acute in WinAnsi; ActualText is a BOM-prefixed UTF-16BE PDF text string.
        var markedGlyph = useActualText
            ? "/Span << /ActualText <FEFF00650301> >> BDC\n<E9> Tj\nEMC\n"
            : "<E9> Tj\n";
        var content = "BT\n/F1 12 Tf\n72 720 Td\n(before ) Tj\n"
            + markedGlyph + "( after) Tj\nET\n";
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
        WriteAscii(output, "xref\n0 6\n0000000000 65535 f \n");
        foreach (var offset in offsets.Skip(1))
            WriteAscii(output, offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        WriteAscii(output, "trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n"
            + xref.ToString(CultureInfo.InvariantCulture) + "\n%%EOF\n");
        return output.ToArray();
    }

    private static void WriteAscii(Stream output, string text) =>
        output.Write(Encoding.ASCII.GetBytes(text));
}
