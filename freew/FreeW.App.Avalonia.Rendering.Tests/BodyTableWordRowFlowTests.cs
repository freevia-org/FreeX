using System.Security.Cryptography;
using Avalonia.Headless;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.IO;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyTableWordRowFlowTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    // Independent Word 365 PDF measurements for this sanitized DOCX, in points from the
    // top of its Letter page. These are physical text baselines, not glyph bounding boxes.
    // Word: Calibri 12; the shipping fallback is Carlito 12. The title differs by <0.01pt.
    // Content bands are separated by the largest authored shared horizontal border extent;
    // neither the cells nor the table author a top/bottom margin or a row height.
    [Fact]
    public Task CustomBordersReserveTheWordMeasuredRowFlow() => Session.Dispatch(() =>
    {
        var document = ReadFixture();
        var source = document.Blocks.OfType<Table>().Single();
        source.Rows.Should().HaveCount(3);
        source.Rows.Should().OnlyContain(row => row.HeightPt == null);
        var before = source.Rows.SelectMany(row => row.Cells)
            .Select(cell => (cell.Borders, Text: cell.Paragraphs.Single().PlainText,
                cell.Paragraphs.Single().Formatting)).ToArray();
        using var view = Paint.Layout(document);
        var native = Paint.Capture(context => view.Render(context), global::Avalonia.Media.Colors.Black);
        var nativeText = string.Concat(native.Runs.Select(run => run.Text));
        var nativeBaselines = native.Runs.SelectMany(run => Enumerable.Repeat(
            (run.Baseline.Y - native.Paper!.Value.Top) / Paint.DipPerPoint, run.Text.Length)).ToArray();
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output);
        SaveEvidence("word-custom-borders.pdf", output.ToArray());
        using var pdf = PdfDocument.Open(output.ToArray());
        pdf.NumberOfPages.Should().Be(1);
        var page = pdf.GetPage(1);
        var text = string.Concat(page.Letters.Select(letter => letter.Value));
        var anchors = new[] { ("04", 83.42), ("Top:thick-red", 109.34),
            ("Dashed-green", 109.34), ("Thick orange", 109.34),
            ("Thick-bottom", 140.30), ("Double borders", 140.30),
            ("Dotted purple", 140.30), ("No border", 171.38),
            ("Wave brown", 171.38), ("Thick gray", 171.38) };
        foreach (var (anchor, expected) in anchors)
        {
            var nativeIndex = nativeText.IndexOf(anchor, StringComparison.Ordinal);
            nativeIndex.Should().BeGreaterThanOrEqualTo(0, $"native painter must retain {anchor}");
            var index = text.IndexOf(anchor, StringComparison.Ordinal);
            index.Should().BeGreaterThanOrEqualTo(0, $"public PDF must retain {anchor}");
            var actual = (double)page.Height - page.Letters[index].StartBaseLine.Y;
            actual.Should().BeApproximately(expected, 0.2, $"{anchor} must follow the independent Word row flow");
            nativeBaselines[nativeIndex].Should().BeApproximately(expected, 0.2,
                $"the native painter must agree with Word for {anchor}, independently of PDF transport");
        }
        source.Rows.SelectMany(row => row.Cells).Select(cell => (cell.Borders,
            Text: cell.Paragraphs.Single().PlainText, cell.Paragraphs.Single().Formatting))
            .Should().Equal(before, "row layout must not author border or paragraph changes");
    }, CancellationToken.None);

    [Fact]
    public Task RemovingTheAuthoredBordersLeavesTheContentOnlyRowAdvance() => Session.Dispatch(() =>
    {
        var document = ReadFixture();
        foreach (var cell in document.Blocks.OfType<Table>().Single().Rows.SelectMany(row => row.Cells))
            cell.Borders = null;
        using var view = Paint.Layout(document);
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output);
        using var pdf = PdfDocument.Open(output.ToArray());
        var page = pdf.GetPage(1);
        var text = string.Concat(page.Letters.Select(letter => letter.Value));
        var baselines = new[] { "Top:thick-red", "Thick-bottom", "No border" }
            .Select(anchor => page.Letters[text.IndexOf(anchor, StringComparison.Ordinal)].StartBaseLine.Y).ToArray();
        (baselines[0] - baselines[1]).Should().BeApproximately(24.967773, 0.2);
        (baselines[1] - baselines[2]).Should().BeApproximately(24.967773, 0.2);
    }, CancellationToken.None);

    private static TextDocument ReadFixture()
    {
        using var stream = typeof(BodyTableWordRowFlowTests).Assembly.GetManifestResourceStream(
            "FreeW.App.Avalonia.Rendering.Tests.Fixtures.custom-cell-borders.docx")!;
        using var bytes = new MemoryStream(); stream.CopyTo(bytes);
        Convert.ToHexString(SHA256.HashData(bytes.ToArray())).Should().Be(
            "941DEC570AC24EEAF778D97DA2ABD41CDBD33659C2365CF4BB237A04B3C5026F");
        bytes.Position = 0;
        return DocxReader.Read(bytes);
    }

    private static void SaveEvidence(string name, byte[] bytes)
    {
        if (Environment.GetEnvironmentVariable("FREEW_WORD_ROW_FLOW_EVIDENCE") is { Length: > 0 } directory)
            File.WriteAllBytes(Path.Combine(directory, name), bytes);
    }
}
