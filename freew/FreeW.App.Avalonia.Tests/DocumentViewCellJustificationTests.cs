using Avalonia;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewCellJustificationTests
{
    [Fact]
    public async Task WrappedCellText_JustifiesNonFinalLinesInLayoutAndPdf()
    {
        await HeadlessUiThread.Run(() =>
        {
            const string text = "alpha bravo charlie delta echo foxtrot golf hotel india juliet kilo lima "
                + "mango nectar olive pepper quartz river silver tender umber velvet willow yellow";

            DocumentView Create(TextAlignment alignment)
            {
                var doc = TextDocument.CreateEmpty();
                doc.Page.WidthPt = 320;
                doc.Page.HeightPt = 600;
                doc.Page.MarginLeftPt = 36;
                doc.Page.MarginRightPt = 36;
                doc.Blocks.Clear();
                var table = Table.Create(1, 1);
                var paragraphs = table.Rows[0].Cells[0].Paragraphs;
                paragraphs.Clear();
                paragraphs.Add(new Paragraph(text)
                {
                    Formatting = ParagraphFormatting.Default with { Alignment = alignment }
                });
                doc.Blocks.Add(table);
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(900, 1000));
                return view;
            }

            var left = Create(TextAlignment.Left);
            var justified = Create(TextAlignment.Justify);
            var leftGlyphs = left.GetPlacedForBlock(0).Where(g => g.Ch != '\0').ToArray();
            var justifiedGlyphs = justified.GetPlacedForBlock(0).Where(g => g.Ch != '\0').ToArray();
            var lines = justifiedGlyphs.GroupBy(g => g.Y).OrderBy(g => g.Key).ToArray();
            lines.Length.Should().BeGreaterThan(1);
            var first = lines[0].Where(g => g.Ch != ' ').ToArray();
            var leftFirst = leftGlyphs.Where(g => Math.Abs(g.Y - leftGlyphs[0].Y) < 0.1 && g.Ch != ' ').ToArray();
            first.Max(g => g.X + g.W).Should().BeGreaterThan(leftFirst.Max(g => g.X + g.W) + 1);

            // The final line remains at natural spacing, including its internal words.
            var last = lines[^1].ToArray();
            var leftLast = leftGlyphs.Where(g => Math.Abs(g.Y - leftGlyphs[^1].Y) < 0.1).ToArray();
            last.Length.Should().Be(leftLast.Length);
            for (var i = 0; i < last.Length; i++)
            {
                last[i].Ch.Should().Be(leftLast[i].Ch);
                last[i].X.Should().BeApproximately(leftLast[i].X, 0.1);
            }

            var pdfText = justified.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
            var alpha = pdfText.Single(op => op.Text.StartsWith("alpha", StringComparison.Ordinal));
            var bravo = pdfText.Single(op => op.Text.StartsWith("bravo", StringComparison.Ordinal));
            var alphaGlyph = justifiedGlyphs[0];
            var bravoGlyph = justifiedGlyphs.First(g => g.Ch == 'b');
            (bravo.X - alpha.X).Should().BeApproximately((bravoGlyph.X - alphaGlyph.X) * 0.75, 0.1);
        });
    }
}
