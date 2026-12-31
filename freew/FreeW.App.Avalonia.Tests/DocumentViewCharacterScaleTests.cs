using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using Free.Shared.Pdf;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewCharacterScaleTests
{
    [Theory]
    [InlineData(50)]
    [InlineData(150)]
    [InlineData(200)]
    public async Task Body_literal_scale_changes_advances_and_pdf_without_changing_text(int percent)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (normal, _) = CreateView(100, "aaaa");
            var (scaled, document) = CreateView(percent, "aaaa");
            var natural = normal.GetPlacedForBlock(0).Where(g => g.Ch == 'a').ToArray();
            var placed = scaled.GetPlacedForBlock(0).Where(g => g.Ch == 'a').ToArray();
            Assert.Equal(4, placed.Length);
            Assert.Equal((natural[1].X - natural[0].X) * percent / 100,
                placed[1].X - placed[0].X, 3);
            var pdf = scaled.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>().Single();
            Assert.Equal("aaaa", pdf.Text);
            Assert.Equal(percent / 100.0, pdf.HorizontalScale, 3);
            Assert.Equal("aaaa", ((Paragraph)document.Blocks[0]).PlainText);

            scaled.MoveCaretToBlockForTest(0, 4);
            scaled.InsertText("X");
            scaled.Undo();
            Assert.Equal("aaaa", ((Paragraph)document.Blocks[0]).PlainText);
            Assert.Equal(percent, ((Paragraph)document.Blocks[0]).Runs[0].Formatting.CharacterScalePercent);
        }));
    }

    [Fact]
    public async Task Expanded_body_text_wraps_earlier_and_rtl_keeps_existing_path()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var text = string.Concat(Enumerable.Repeat("word ", 40));
            var (normal, _) = CreateView(100, text, narrow: true);
            var (expanded, _) = CreateView(150, text, narrow: true);
            int Lines(DocumentView view) => view.GetPlacedForBlock(0)
                .Where(g => g.Ch == 'w').Select(g => g.Y).Distinct().Count();
            Assert.True(Lines(expanded) > Lines(normal));

            var (complex, _) = CreateView(150, "\u05e9\u05dc\u05d5\u05dd");
            var pdf = complex.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>().ToArray();
            Assert.NotEmpty(pdf);
            Assert.All(pdf, op => Assert.Equal(1, op.HorizontalScale));
        }));
    }

    [Fact]
    public async Task Uniform_scaled_unicode_keeps_shaped_clusters_and_pdf_scale()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            const string text = "e\u0301cole office";
            var (normal, _) = CreateView(100, text);
            var (scaled, _) = CreateView(150, text);
            var natural = normal.GetPlacedForBlock(0).Where(g => g.Ch == 'c').First().X
                - normal.GetPlacedForBlock(0).First(g => g.Ch == 'e').X;
            var expanded = scaled.GetPlacedForBlock(0).Where(g => g.Ch == 'c').First().X
                - scaled.GetPlacedForBlock(0).First(g => g.Ch == 'e').X;
            Assert.Equal(natural * 1.5, expanded, 1);
            var ops = scaled.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>().ToArray();
            Assert.NotEmpty(ops);
            Assert.All(ops, op => Assert.Equal(1.5, op.HorizontalScale));
            Assert.Equal(text, string.Concat(ops.Select(op => op.Text)));
            Assert.Contains(ops, op => op.Glyphs is { Count: > 0 });
        }));
    }

    private static (DocumentView, TextDocument) CreateView(int percent, string text, bool narrow = false)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        if (narrow)
        {
            doc.Page.WidthPt = 260;
            doc.Page.MarginLeftPt = doc.Page.MarginRightPt = 36;
        }
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run(text) { Formatting = RunFormatting.Default with
            { FontSizePt = 12, CharacterScalePercent = percent } });
        doc.Blocks.Add(paragraph);
        var view = new DocumentView();
        view.LoadDocument(doc);
        view.Measure(new Size(800, 4000));
        return (view, doc);
    }
}
