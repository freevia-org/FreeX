using System.Globalization;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics.Operations.MarkedContent;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.Writer;

namespace FreeW.Core.IO.Tests;

public sealed class PdfActualTextProvenanceTests
{
    [Theory]
    [InlineData("single")]
    [InlineData("array")]
    [InlineData("repeated-first")]
    [InlineData("repeated-last")]
    [InlineData("shared")]
    [InlineData("split")]
    [InlineData("form")]
    [InlineData("same-position")]
    [InlineData("same-sequence-position")]
    [InlineData("transformed-inherited")]
    public void Load_StreamLayoutsPreserveOutsideComponentsAndDistinctLogicalOccurrences(string scenario)
    {
        var bytes = BuildFixture(scenario);
        var originalBytes = bytes.ToArray();
        using var stream = new MemoryStream(bytes);

        var document = new PdfFileAdapter().Load(stream);

        string[] expected = scenario switch
        {
            "shared" => ["eMARK", "eMARK"],
            "repeated-first" or "repeated-last" => ["eMARKeMARK Z"],
            "same-position" => ["eMARKeMARK"],
            "same-sequence-position" => ["MARK"],
            _ => ["eMARK"],
        };
        Assert.Equal(expected, document.Blocks.OfType<Paragraph>().Select(paragraph => paragraph.PlainText));
        Assert.Equal(originalBytes, bytes);
    }

    [Theory]
    [InlineData("single")]
    [InlineData("array")]
    [InlineData("repeated-first")]
    [InlineData("repeated-last")]
    [InlineData("shared")]
    [InlineData("split")]
    [InlineData("form")]
    [InlineData("same-position")]
    [InlineData("same-sequence-position")]
    [InlineData("transformed-inherited")]
    public void PrivateNeutralPageCopyPreservesDecodedGlyphsGeometryAndOriginalTokens(string scenario)
    {
        var source = BuildFixture(scenario);
        var originalBytes = source.ToArray();
        using var pdf = PdfDocument.Open(source);
        var tokens = new[] { 6, 7, 8 }.Select(number => pdf.Structure.GetObject(new IndirectReference(number, 0)).Data).ToArray();
        for (var number = 1; number <= pdf.NumberOfPages; number++)
        {
            var original = pdf.GetPage(number);
            if (scenario == "same-sequence-position")
            {
                Assert.Equal(2, original.Letters.Count);
                Assert.Equal(original.Letters[0].TextSequence, original.Letters[1].TextSequence);
                Assert.Equal(original.Letters[0].GlyphRectangle, original.Letters[1].GlyphRectangle);
            }
            var before = original.Letters.Select(Describe).ToArray();
            var logical = Descendants(original.GetMarkedContents()).Where(element => element.ActualText is not null)
                .Select(element => element.ActualText).ToArray();

            using var builder = new PdfDocumentBuilder { IncludeDocumentInformation = false };
            var page = builder.AddPage(pdf, number);
            page.SelectContentStream(0);
            page.NewContentStreamBefore();
            page.CurrentStream.Operations.Add(new BeginMarkedContent(NameToken.Create("FreeWImportSource")));
            page.SelectContentStream(page.ContentStreams.Count - 1);
            page.NewContentStreamAfter();
            page.CurrentStream.Operations.Add(EndMarkedContent.Value);
            using var trace = PdfDocument.Open(builder.Build());
            var traced = trace.GetPage(1);

            Assert.Equal(before, traced.Letters.Select(Describe));
            Assert.Equal(logical, Descendants(traced.GetMarkedContents()).Where(element => element.ActualText is not null)
                .Select(element => element.ActualText));
            var retained = Descendants(traced.GetMarkedContents()).SelectMany(element => element.Letters).ToArray();
            Assert.Contains(retained, letter => letter.Value == "e"
                && !traced.Letters.Any(item => ReferenceEquals(item, letter)));
            Assert.Equal(before, pdf.GetPage(number).Letters.Select(Describe));
            for (var index = 0; index < tokens.Length; index++)
                Assert.Equal(DescribeToken(tokens[index]),
                    DescribeToken(pdf.Structure.GetObject(new IndirectReference(index + 6, 0)).Data));
        }
        Assert.Equal(originalBytes, source);
    }

    [Fact]
    public void AbortedPrivateCopyLeavesSourceScannerAndBytesUntouched()
    {
        var bytes = BuildFixture("shared");
        var originalBytes = bytes.ToArray();
        using var pdf = PdfDocument.Open(bytes);
        var stream = pdf.Structure.GetObject(new IndirectReference(6, 0)).Data;
        var before = pdf.GetPage(1).Letters.Select(Describe).ToArray();

        Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            using var builder = new PdfDocumentBuilder { IncludeDocumentInformation = false };
            var page = builder.AddPage(pdf, 1);
            page.SelectContentStream(0);
            page.NewContentStreamBefore();
            page.CurrentStream.Operations.Add(new BeginMarkedContent(NameToken.Create("FreeWImportSource")));
            throw new InvalidOperationException("Abort only this private verification copy.");
        }));

        Assert.Equal(DescribeToken(stream), DescribeToken(pdf.Structure.GetObject(new IndirectReference(6, 0)).Data));
        Assert.Equal(before, pdf.GetPage(1).Letters.Select(Describe));
        Assert.Equal(before, pdf.GetPage(2).Letters.Select(Describe));
        Assert.Equal(originalBytes, bytes);
    }

    [Fact]
    public void Load_LargerCoincidentStaleClustersRetainLogicalTextAndUnmodifiedSource()
    {
        const int clusters = 1000;
        var bytes = BuildFixture("large-coincident");
        var originalBytes = bytes.ToArray();
        using (var pdf = PdfDocument.Open(bytes))
        {
            var letters = pdf.GetPage(1).Letters;
            Assert.Equal(clusters, letters.Count);
            Assert.All(letters, letter => Assert.Equal("e\u0301", letter.Value));
            Assert.All(letters, letter => Assert.Equal(letters[0].GlyphRectangle, letter.GlyphRectangle));
            Assert.All(letters, letter => Assert.Equal(letters[0].TextSequence, letter.TextSequence));
        }
        using var stream = new MemoryStream(bytes);

        var paragraphs = new PdfFileAdapter().Load(stream).Blocks.OfType<Paragraph>()
            .Select(paragraph => paragraph.PlainText).ToArray();

        // Exact recovery or the documented physical+logical fallback are both loss-preserving.
        Assert.Equal(1, paragraphs.Count(text => text == "MARK"));
        if (paragraphs.Length > 1)
            Assert.Equal([string.Concat(Enumerable.Repeat("e\u0301", clusters)), "MARK"], paragraphs);
        Assert.Equal(originalBytes, bytes);
    }

    private static string DescribeToken(IToken token)
    {
        var stream = Assert.IsType<StreamToken>(token);
        return stream.StreamDictionary.ToString() + ":" + Convert.ToHexString(stream.Data.ToArray());
    }

    private static object Describe(Letter letter) => new
    {
        letter.Value,
        letter.GlyphRectangle,
        letter.StartBaseLine,
        letter.EndBaseLine,
        letter.Width,
        letter.FontName,
        letter.FontSize,
        letter.PointSize,
        letter.TextSequence,
    };

    private static IEnumerable<MarkedContentElement> Descendants(IReadOnlyList<MarkedContentElement> roots)
    {
        foreach (var root in roots)
        {
            yield return root;
            foreach (var child in Descendants(root.Children))
                yield return child;
        }
    }

    private static byte[] BuildFixture(string scenario)
    {
        const string prefix = "BT /F1 12 Tf 72 720 Td <65> Tj -6 0 Td\n";
        const string begin = "/Span << /ActualText <FEFF004D00410052004B> >> BDC\n";
        const string end = "<01> Tj EMC ET\n";
        var cluster = prefix + begin + end;
        var streamA = cluster;
        var streamB = "BT /F1 12 Tf 140 720 Td (Z) Tj ET\n";
        var references = "6 0 R";
        switch (scenario)
        {
            case "array": streamA = prefix; streamB = begin + end; references = "[6 0 R 7 0 R]"; break;
            case "split": streamA = prefix + begin; streamB = end; references = "[6 0 R 7 0 R]"; break;
            case "repeated-first": references = "[6 0 R 7 0 R 6 0 R]"; break;
            case "repeated-last": references = "[7 0 R 6 0 R 6 0 R]"; break;
            case "form": streamA = "q /Fm Do Q\n"; break;
            case "same-position": streamA = cluster + cluster; break;
            case "same-sequence-position":
                streamA = "BT /F1 12 Tf 72 720 Td " + begin + "[<6501> 806 <6501>] TJ EMC ET\n";
                break;
            case "large-coincident":
                streamA = "BT /F1 12 Tf 72 720 Td " + begin + "["
                    + string.Join(" 806 ", Enumerable.Repeat("<6501>", 1000)) + "] TJ EMC ET\n";
                break;
        }
        const string cmap = "/CIDInit /ProcSet findresource begin 12 dict begin begincmap\n"
            + "/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n"
            + "/CMapName /SyntheticUnicode def /CMapType 2 def\n"
            + "1 begincodespacerange <00> <FF> endcodespacerange\n"
            + "2 beginbfchar <65> <0065> <01> <0301> endbfchar\n"
            + "endcmap CMapName currentdict /CMap defineresource pop end end\n";
        var page = "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] "
            + "/Resources << /Font << /F1 4 0 R >> /XObject << /Fm 8 0 R >> >> /Contents " + references + " >>";
        if (scenario == "transformed-inherited")
            page = "<< /Type /Page /Parent 2 0 R /CropBox [12 24 580 760] /UserUnit 2 /Contents 6 0 R >>";
        List<string> objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            scenario == "shared" ? "<< /Type /Pages /Kids [3 0 R 9 0 R] /Count 2 >>"
                : "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            page,
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding "
                + "<< /Type /Encoding /BaseEncoding /WinAnsiEncoding /Differences [1 /acutecomb] >> /ToUnicode 5 0 R >>",
            Stream(cmap),
            Stream(streamA),
            Stream(streamB),
            Stream(cluster, "/Type /XObject /Subtype /Form /BBox [0 0 612 792] /Resources << /Font << /F1 4 0 R >> >> "),
        ];
        if (scenario == "shared")
            objects.Add(page);
        if (scenario == "transformed-inherited")
            objects[1] = "<< /Type /Pages /Kids [3 0 R] /Count 1 /MediaBox [0 0 612 792] /Rotate 90 "
                + "/Resources << /Font << /F1 4 0 R >> /XObject << /Fm 8 0 R >> >> >>";
        using var output = new MemoryStream();
        Write("%PDF-1.7\n");
        var offsets = new List<long>();
        foreach (var item in objects)
        {
            offsets.Add(output.Position);
            Write(offsets.Count.ToString(CultureInfo.InvariantCulture) + " 0 obj\n" + item + "\nendobj\n");
        }
        var xref = output.Position;
        var count = (objects.Count + 1).ToString(CultureInfo.InvariantCulture);
        Write("xref\n0 " + count + "\n0000000000 65535 f \n");
        foreach (var offset in offsets)
            Write(offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        Write("trailer\n<< /Size " + count + " /Root 1 0 R >>\nstartxref\n"
            + xref.ToString(CultureInfo.InvariantCulture) + "\n%%EOF\n");
        return output.ToArray();

        void Write(string text) => output.Write(Encoding.ASCII.GetBytes(text));
        static string Stream(string content, string properties = "") =>
            "<< " + properties + "/Length " + Encoding.ASCII.GetByteCount(content).ToString(CultureInfo.InvariantCulture)
            + " >>\nstream\n" + content + "endstream";
    }
}
