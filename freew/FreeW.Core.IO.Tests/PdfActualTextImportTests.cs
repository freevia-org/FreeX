using System.Globalization;
using System.IO;
using System.Text;
using UglyToad.PdfPig;
using Xunit.Abstractions;

namespace FreeW.Core.IO.Tests;

public sealed class PdfActualTextImportTests(ITestOutputHelper output)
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

    public static TheoryData<string, string, string> ReplacementCases => new()
    {
        { "WinAnsi ligature expansion", ActualText("OE", "<8C> Tj\n"), "OE" },
        { "Several show operations replaced once", ActualText("logical", "(A) Tj\n[(B) 0 (C)] TJ\n"), "logical" },
        { "Sibling replacements and unmarked separator", ActualText("one", "(A) Tj\n")
            + "(/) Tj\n" + ActualText("two", "(B) Tj\n"), "one/two" },
        { "Adjacent replacements do not invent a word break", ActualText("a", "(A) Tj\n")
            + ActualText("b", "(B) Tj\n"), "ab" },
        { "Unmarked parent retains its text around nested replacement", "/P BMC\n(A) Tj\n"
            + ActualText("logical", "(BC) Tj\n") + "(D) Tj\nEMC\n", "AlogicalD" },
        { "Outermost replacement owns nested replacement", ActualText("outer", "(A) Tj\n"
            + ActualText("inner", "(B) Tj\n") + "(C) Tj\n"), "outer" },
        { "Empty replacement suppresses all enclosed glyphs", ActualText("", "(XYZ) Tj\n"), "" },
        { "Exact logical soft hyphen survives", ActualText("co\u00adoperate", "(X) Tj\n"), "co\u00adoperate" },
    };

    [Theory]
    [MemberData(nameof(ReplacementCases))]
    public void Load_ReplacementScopePreservesLogicalTextOnce(
        string scenario, string middleContent, string expectedMiddle)
    {
        using var stream = new MemoryStream(BuildPdfWithMiddleContent(middleContent));

        var document = new PdfFileAdapter().Load(stream);

        var paragraph = Assert.Single(document.Blocks.OfType<Paragraph>());
        Assert.True(paragraph.PlainText == "before " + expectedMiddle + " after",
            scenario + ": " + paragraph.PlainText);
    }

    [Fact]
    public void Load_EmptyReplacementOnly_DoesNotCreatePhantomText()
    {
        using var stream = new MemoryStream(BuildPdfContent(
            "BT\n/F1 12 Tf\n72 720 Td\n" + ActualText("", "(XYZ) Tj\n") + "ET\n"));

        var document = new PdfFileAdapter().Load(stream);

        Assert.Equal("", Assert.Single(document.Blocks.OfType<Paragraph>()).PlainText);
    }

    [Theory]
    [InlineData("logical ")]
    [InlineData("logical\u00a0")]
    [InlineData("logical\u2003")]
    public void Load_ActualTextTrailingWhitespaceIsAuthoredLogicalText(string logicalText)
    {
        using var stream = new MemoryStream(BuildPdfContent(
            "BT\n/F1 12 Tf\n72 720 Td\n" + ActualText(logicalText, "(X) Tj\n") + "ET\n"));

        var document = new PdfFileAdapter().Load(stream);

        Assert.Equal(logicalText, Assert.Single(document.Blocks.OfType<Paragraph>()).PlainText);
    }

    [Fact]
    public void Load_UnmarkedTrailingWhitespaceRetainsExistingTrimming()
    {
        using var stream = new MemoryStream(BuildPdfContent("BT\n/F1 12 Tf\n72 720 Td\n(X ) Tj\nET\n"));

        var document = new PdfFileAdapter().Load(stream);

        Assert.Equal("X", Assert.Single(document.Blocks.OfType<Paragraph>()).PlainText);
    }

    private static string ActualText(string text, string drawingOperations) =>
        "/Span << /ActualText <FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text))
        + "> >> BDC\n" + drawingOperations + "EMC\n";

    [Fact]
    public void Load_SeparatelyEncodedCombiningGlyphsRetainReplacementOwnershipAfterParserMerge()
    {
        var content = "BT\n/F1 12 Tf\n72 720 Td\n"
            + ActualText("logical", "<65> Tj\n-6 0 Td\n<01> Tj\n") + "ET\n";
        var bytes = BuildPdfPages([content], CombiningToUnicode);
        using (var pdf = PdfDocument.Open(bytes))
        {
            var page = pdf.GetPage(1);
            Assert.Equal("e\u0301", page.Text);
            Assert.Equal("e\u0301", Assert.Single(page.Letters).Value);
            Assert.Equal("logical", Assert.Single(page.GetMarkedContents()).ActualText);
        }

        using var stream = new MemoryStream(bytes);
        var document = new PdfFileAdapter().Load(stream);

        Assert.Equal("logical", Assert.Single(document.Blocks.OfType<Paragraph>()).PlainText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_CombiningMergeAcrossMarkedBoundaryPreservesOutsideLogicalText(bool markedBase)
    {
        var baseContent = markedBase ? ActualText("BASE", "<65> Tj\n") : "<65> Tj\n";
        var accentContent = markedBase ? "<01> Tj\n" : ActualText("MARK", "<01> Tj\n");
        var bytes = BuildPdfPages([
            "BT\n/F1 12 Tf\n72 720 Td\n" + baseContent + "-6 0 Td\n" + accentContent + "ET\n",
        ], CombiningToUnicode);
        using (var pdf = PdfDocument.Open(bytes))
        {
            var page = pdf.GetPage(1);
            Assert.Equal("e\u0301", page.Text);
            Assert.Equal("e\u0301", Assert.Single(page.Letters).Value);
            var owner = Assert.Single(page.GetMarkedContents());
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
            {
                markedBase,
                PageLetters = page.Letters.Select(letter => new { letter.Value, letter.TextSequence }),
                OwnerLetters = owner.Letters.Select(letter => new
                {
                    letter.Value,
                    letter.TextSequence,
                    PageReferenceIndex = page.Letters.ToList().FindIndex(item => ReferenceEquals(item, letter)),
                }),
            }));
        }

        using var stream = new MemoryStream(bytes);
        var document = new PdfFileAdapter().Load(stream);

        Assert.Equal(markedBase ? "BASE\u0301" : "eMARK",
            Assert.Single(document.Blocks.OfType<Paragraph>()).PlainText);
    }

    private const string CombiningToUnicode = "/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n"
        + "/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n"
        + "/CMapName /SyntheticUnicode def\n/CMapType 2 def\n"
        + "1 begincodespacerange\n<00> <FF>\nendcodespacerange\n"
        + "2 beginbfchar\n<65> <0065>\n<01> <0301>\nendbfchar\n"
        + "endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n";

    [Fact]
    public void Load_CombiningBaseAndAccentWithDistinctOwnersPreservesBothReplacementsOnce()
    {
        using var stream = new MemoryStream(BuildPdfPages([
            "BT /F1 12 Tf 72 720 Td " + ActualText("BASE", "<65> Tj\n")
                + ActualText("MARK", "<01> Tj\n") + "ET\n",
        ], CombiningToUnicode));

        var document = new PdfFileAdapter().Load(stream);

        Assert.Equal("BASEMARK", Assert.Single(document.Blocks.OfType<Paragraph>()).PlainText);
    }

    [Fact]
    public void Load_CoincidentIndependentBasesAndMarkedAccentPreserveBothOutsideBases()
    {
        var bytes = BuildPdfPages([
            "BT /F1 12 Tf -6.672 Tc 72 720 Td <6565> Tj " + ActualText("MARK", "<01> Tj\n") + "ET\n",
        ], CombiningToUnicode);
        using (var pdf = PdfDocument.Open(bytes))
        {
            var letters = pdf.GetPage(1).Letters;
            Assert.Equal(["e", "e\u0301"], letters.Select(letter => letter.Value));
            Assert.Equal(letters[0].GlyphRectangle, letters[1].GlyphRectangle);
            Assert.Equal(letters[0].TextSequence, letters[1].TextSequence);
        }
        using var stream = new MemoryStream(bytes);

        var document = new PdfFileAdapter().Load(stream);

        Assert.Equal("eeMARK", Assert.Single(document.Blocks.OfType<Paragraph>()).PlainText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_WidePhysicalGapRetainsWordHeuristicOnlyBetweenDifferentOwners(bool sameOwner)
    {
        var content = sameOwner ? ActualText("logical", "(A) Tj 60 0 Td (B) Tj\n")
            : ActualText("first", "(A) Tj\n") + "60 0 Td\n" + ActualText("second", "(B) Tj\n");
        using var stream = new MemoryStream(BuildPdfContent("BT /F1 12 Tf 72 720 Td " + content + "ET\n"));

        var document = new PdfFileAdapter().Load(stream);

        Assert.Equal(sameOwner ? "logical" : "first second",
            Assert.Single(document.Blocks.OfType<Paragraph>()).PlainText);
        using var unmarked = new MemoryStream(BuildPdfContent("BT /F1 12 Tf 72 720 Td (A) Tj 60 0 Td (B) Tj ET\n"));
        Assert.Equal("A B", Assert.Single(new PdfFileAdapter().Load(unmarked).Blocks.OfType<Paragraph>()).PlainText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NeutralTraceRootRetainsOutsidePredecessorAndExactMergedSnapshot(bool markedBase)
    {
        var baseContent = markedBase ? ActualText("BASE", "<65> Tj\n") : "<65> Tj\n";
        var accentContent = markedBase ? "<01> Tj\n" : ActualText("MARK", "<01> Tj\n");
        var bytes = BuildPdfPages([
            "/FreeWImportSource BMC\nBT\n/F1 12 Tf\n72 720 Td\n" + baseContent
                + "-6 0 Td\n" + accentContent + "ET\nEMC\n",
        ], CombiningToUnicode);
        using var pdf = PdfDocument.Open(bytes);
        var page = pdf.GetPage(1);
        var merged = Assert.Single(page.Letters);
        Assert.Equal("e\u0301", merged.Value);
        var root = Assert.Single(page.GetMarkedContents());
        Assert.Null(root.ActualText);
        var owner = Assert.Single(root.Children);
        var marked = Assert.Single(owner.Letters);
        var unmarked = Assert.Single(root.Letters);
        var predecessor = markedBase ? marked : unmarked;
        var successor = markedBase ? unmarked : marked;
        Assert.Equal("e", predecessor.Value);
        Assert.Equal("e\u0301", successor.Value);
        Assert.Same(merged, successor);
        Assert.DoesNotContain(page.Letters, letter => ReferenceEquals(letter, predecessor));
        Assert.Same(predecessor.Font, successor.Font);
        Assert.Equal(predecessor.GlyphRectangle, successor.GlyphRectangle);
        Assert.Equal(predecessor.TextSequence, successor.TextSequence);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_GlyphlessReplacementWithUnambiguousInkBoundsFitsBetweenExistingLetters(bool image)
    {
        var drawing = image
            ? "q\n8 0 0 8 90 720 cm\nBI /W 1 /H 1 /BPC 8 /CS /G /F /AHx ID\nFF>\nEI\nQ\n"
            : "90 720 8 8 re f\n";
        var content = "BT /F1 12 Tf 72 720 Td (A) Tj ET\n"
            + ActualText("logical", drawing) + "BT /F1 12 Tf 120 720 Td (B) Tj ET\n";
        var bytes = BuildPdfContent(content);
        using (var pdf = PdfDocument.Open(bytes))
        {
            var owner = Assert.Single(pdf.GetPage(1).GetMarkedContents());
            Assert.Empty(owner.Letters);
            Assert.Equal("logical", owner.ActualText);
            if (image)
                Assert.Single(owner.Images);
            else
                Assert.Single(owner.Paths);
        }

        using var stream = new MemoryStream(bytes);
        var document = new PdfFileAdapter().Load(stream);

        Assert.Equal("AlogicalB", Assert.Single(document.Blocks.OfType<Paragraph>()).PlainText);
    }

    [Fact]
    public void Load_GlyphlessOuterOwnerIncludesNestedInkExactlyOnce()
    {
        var content = "BT /F1 12 Tf 72 720 Td (A) Tj ET\n"
            + ActualText("outer", ActualText("inner", "90 720 8 8 re f\n"))
            + "BT /F1 12 Tf 120 720 Td (B) Tj ET\n";
        using var stream = new MemoryStream(BuildPdfContent(content));

        var document = new PdfFileAdapter().Load(stream);

        Assert.Equal("AouterB", Assert.Single(document.Blocks.OfType<Paragraph>()).PlainText);
    }

    [Theory]
    [InlineData("")]
    [InlineData("70 710 70 30 re f\n")]
    [InlineData("90 720 8 8 re W n\n")]
    public void Load_UnplacedOrAmbiguousReplacementFollowsPositionedTextWithoutInventedSeparators(string drawing)
    {
        var content = "BT /F1 12 Tf 72 720 Td (A) Tj ET\n"
            + ActualText("e\u0301 ", drawing) + ActualText("tail\u00ad", "")
            + "BT /F1 12 Tf 120 720 Td (B) Tj ET\n";
        using var stream = new MemoryStream(BuildPdfContent(content));

        var document = new PdfFileAdapter().Load(stream);

        Assert.Equal(["A B", "e\u0301 tail\u00ad"],
            document.Blocks.OfType<Paragraph>().Select(paragraph => paragraph.PlainText));
    }

    [Fact]
    public void Load_EmptyGlyphlessReplacementDoesNotCreateFallbackParagraph()
    {
        using var stream = new MemoryStream(BuildPdfWithMiddleContent(ActualText("", "90 720 8 8 re f\n")));

        var document = new PdfFileAdapter().Load(stream);

        Assert.Equal("before  after", Assert.Single(document.Blocks.OfType<Paragraph>()).PlainText);
    }

    [Fact]
    public void Load_GlyphlessFallbackKeepsPageOrderAndMarkedTreeOrder()
    {
        using var stream = new MemoryStream(BuildPdfPages([
            "BT /F1 12 Tf 72 720 Td (page1) Tj ET\n"
                + ActualText("outer", ActualText("discarded", "")) + ActualText("tail", ""),
            "BT /F1 12 Tf 72 720 Td (page2) Tj ET\n" + ActualText("last", ""),
        ]));

        var document = new PdfFileAdapter().Load(stream);

        Assert.Equal(["page1", "outertail", "page2", "last"],
            document.Blocks.OfType<Paragraph>().Select(paragraph => paragraph.PlainText));
    }

    private static byte[] BuildPdf(bool useActualText)
    {
        // No metadata, embedded fonts, writer-specific conventions, or binary fixtures.
        // E9 is e-acute in WinAnsi; ActualText is a BOM-prefixed UTF-16BE PDF text string.
        var markedGlyph = useActualText
            ? "/Span << /ActualText <FEFF00650301> >> BDC\n<E9> Tj\nEMC\n"
            : "<E9> Tj\n";
        return BuildPdfWithMiddleContent(markedGlyph);
    }

    private static byte[] BuildPdfWithMiddleContent(string middleContent) =>
        BuildPdfContent("BT\n/F1 12 Tf\n72 720 Td\n(before ) Tj\n"
            + middleContent + "( after) Tj\nET\n");

    private static byte[] BuildPdfContent(string content) => BuildPdfPages([content]);

    private static byte[] BuildPdfPages(string[] pageContents, string? toUnicode = null)
    {
        var content = pageContents[0];
        List<string> objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] "
                + "/Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Length " + Encoding.ASCII.GetByteCount(content).ToString(CultureInfo.InvariantCulture)
                + " >>\nstream\n" + content + "endstream",
        ];
        var pageReferences = new List<string> { "3 0 R" };
        foreach (var additionalContent in pageContents.Skip(1))
        {
            var pageNumber = objects.Count + 1;
            pageReferences.Add(pageNumber.ToString(CultureInfo.InvariantCulture) + " 0 R");
            objects.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] "
                + "/Resources << /Font << /F1 4 0 R >> >> /Contents "
                + (pageNumber + 1).ToString(CultureInfo.InvariantCulture) + " 0 R >>");
            objects.Add("<< /Length " + Encoding.ASCII.GetByteCount(additionalContent).ToString(CultureInfo.InvariantCulture)
                + " >>\nstream\n" + additionalContent + "endstream");
        }
        objects[1] = "<< /Type /Pages /Kids [" + string.Join(" ", pageReferences) + "] /Count "
            + pageContents.Length.ToString(CultureInfo.InvariantCulture) + " >>";
        if (toUnicode is not null)
        {
            // The pinned Base14 parser also uses Encoding/Differences; keep that
            // standard fallback consistent with this fixture's explicit ToUnicode.
            objects[3] = objects[3].Replace("/Encoding /WinAnsiEncoding",
                "/Encoding << /Type /Encoding /BaseEncoding /WinAnsiEncoding /Differences [1 /acutecomb] >>");
            objects[3] = objects[3][..^2] + " /ToUnicode "
                + (objects.Count + 1).ToString(CultureInfo.InvariantCulture) + " 0 R >>";
            objects.Add("<< /Length " + Encoding.ASCII.GetByteCount(toUnicode).ToString(CultureInfo.InvariantCulture)
                + " >>\nstream\n" + toUnicode + "endstream");
        }

        using var output = new MemoryStream();
        WriteAscii(output, "%PDF-1.7\n");
        var offsets = new List<long> { 0 };
        for (var index = 0; index < objects.Count; index++)
        {
            offsets.Add(output.Position);
            WriteAscii(output, (index + 1).ToString(CultureInfo.InvariantCulture)
                + " 0 obj\n" + objects[index] + "\nendobj\n");
        }

        var xref = output.Position;
        var objectCount = (objects.Count + 1).ToString(CultureInfo.InvariantCulture);
        WriteAscii(output, "xref\n0 " + objectCount + "\n0000000000 65535 f \n");
        foreach (var offset in offsets.Skip(1))
            WriteAscii(output, offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        WriteAscii(output, "trailer\n<< /Size " + objectCount + " /Root 1 0 R >>\nstartxref\n"
            + xref.ToString(CultureInfo.InvariantCulture) + "\n%%EOF\n");
        return output.ToArray();
    }

    private static void WriteAscii(Stream output, string text) =>
        output.Write(Encoding.ASCII.GetBytes(text));
}
