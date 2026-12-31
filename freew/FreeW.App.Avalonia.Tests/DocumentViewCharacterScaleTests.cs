using Avalonia;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using Free.Shared.Pdf;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewCharacterScaleTests
{
    [Fact]
    public async Task Scaled_literal_cell_generated_hyphen_uses_the_run_scale_in_pdf()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.WidthPt = 100;
            doc.Page.HeightPt = 300;
            doc.Page.MarginLeftPt = doc.Page.MarginRightPt = 20;
            doc.Page.MarginTopPt = doc.Page.MarginBottomPt = 20;
            doc.Page.AutoHyphenation = true;
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("characteristically");
            table.Rows[0].Cells[0].Paragraphs[0].Runs[0].Formatting =
                RunFormatting.Default with { FontSizePt = 18, CharacterScalePercent = 150 };
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(400, 4000));
            Assert.NotEmpty(view.AutomaticHyphenGlyphs);
            var pdf = view.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>();
            Assert.Contains(pdf, op => op.Text.Contains('-') && op.HorizontalScale == 1.5);
        }));
    }

    [Theory]
    [InlineData(50)]
    [InlineData(150)]
    public async Task Horizontal_literal_cell_scale_controls_advances_hit_testing_and_pdf(int percent)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            static DocumentView CellView(int scale, string text)
            {
                var doc = TextDocument.CreateEmpty();
                doc.Blocks.Clear();
                var table = Table.Create(1, 1);
                var cell = new TableCell(text);
                cell.Paragraphs[0].Runs[0].Formatting = RunFormatting.Default with
                    { FontSizePt = 12, CharacterScalePercent = scale };
                table.Rows[0].Cells[0] = cell;
                doc.Blocks.Add(table);
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(816, 4000));
                return view;
            }

            var normal = CellView(100, "aaaa");
            var scaled = CellView(percent, "aaaa");
            var natural = normal.GetPlacedForBlock(0).Where(g => g.Ch == 'a').ToArray();
            var placed = scaled.GetPlacedForBlock(0).Where(g => g.Ch == 'a').ToArray();
            Assert.Equal(4, placed.Length);
            Assert.Equal((natural[1].X - natural[0].X) * percent / 100,
                placed[1].X - placed[0].X, 3);
            var hit = scaled.HitTextOffsetForTest(new Point(placed[1].X + placed[1].W * .2,
                placed[1].Y + placed[1].LineHeight / 2));
            Assert.Equal(1, hit!.Value.CellOffset);
            var pdf = scaled.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>().ToArray();
            Assert.Contains(pdf, op => op.Text == "aaaa" && op.HorizontalScale == percent / 100.0);

            var text = string.Concat(Enumerable.Repeat("word ", 80));
            int Lines(DocumentView view) => view.GetPlacedForBlock(0)
                .Where(g => g.Ch == 'w').Select(g => g.Y).Distinct().Count();
            Assert.True(Lines(CellView(150, text)) > Lines(CellView(100, text)));
        }));
    }

    [Fact]
    public async Task Horizontal_literal_cell_scale_preserves_combining_text()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            static DocumentView CellView(int scale)
            {
                var doc = TextDocument.CreateEmpty();
                doc.Blocks.Clear();
                var table = Table.Create(1, 1);
                var cell = new TableCell("e\u0301e\u0301");
                cell.Paragraphs[0].Runs[0].Formatting = RunFormatting.Default with
                    { FontSizePt = 12, CharacterScalePercent = scale };
                table.Rows[0].Cells[0] = cell;
                doc.Blocks.Add(table);
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(816, 4000));
                return view;
            }

            var normal = CellView(100).GetPlacedForBlock(0).Where(g => g.Ch == 'e').ToArray();
            var scaled = CellView(150);
            var letters = scaled.GetPlacedForBlock(0).Where(g => g.Ch == 'e').ToArray();
            Assert.Equal(2, letters.Length);
            Assert.Equal((normal[1].X - normal[0].X) * 1.5, letters[1].X - letters[0].X, 2);
            var pdf = scaled.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>().ToArray();
            Assert.Contains(pdf, op => op.Text == "e\u0301e\u0301" && op.HorizontalScale == 1.5);
        }));
    }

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
    public async Task Expanded_body_text_wraps_earlier_and_rtl_scales_in_pdf()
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
            Assert.All(pdf, op => Assert.Equal(1.5, op.HorizontalScale));
        }));
    }

    [Fact]
    public async Task Mixed_unicode_scales_preserve_cluster_geometry_and_pdf_spans()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("éé", RunFormatting.Default with { FontSizePt = 12, CharacterScalePercent = 150 }));
            paragraph.Runs.Add(new Run("öö", RunFormatting.Default with { FontSizePt = 12, CharacterScalePercent = 50 }));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 4000));
            var placed = view.GetPlacedForBlock(0).Where(g => g.Ch is 'é' or 'ö').ToArray();
            var (normalE, _) = CreateView(100, "éé");
            var (normalO, _) = CreateView(100, "öö");
            double Advance(DocumentView v, char ch)
            {
                var chars = v.GetPlacedForBlock(0).Where(g => g.Ch == ch).ToArray();
                return chars[1].X - chars[0].X;
            }
            Assert.Equal(4, placed.Length);
            Assert.Equal(Advance(normalE, 'é') * 1.5, placed[1].X - placed[0].X, 1);
            Assert.Equal(Advance(normalO, 'ö') * .5, placed[3].X - placed[2].X, 1);
            var hit = view.HitTextOffsetForTest(new Point(placed[2].X + (placed[3].X - placed[2].X) * .2,
                placed[2].Y + 2));
            Assert.Equal(2, hit!.Value.Offset);
            var pdf = view.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>().ToArray();
            Assert.Contains(pdf, op => op.HorizontalScale == 1.5 && op.Text.Contains('é'));
            Assert.Contains(pdf, op => op.HorizontalScale == .5 && op.Text.Contains('ö'));
        }));
    }

    [Fact]
    public async Task Mixed_scale_italic_glyphs_are_drawn_without_advance_box_clipping()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("fí", RunFormatting.Default with
                { FontSizePt = 24, Italic = true, CharacterScalePercent = 150 }));
            paragraph.Runs.Add(new Run("jü", RunFormatting.Default with
                { FontSizePt = 24, Italic = true, CharacterScalePercent = 50 }));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));
            var drawing = new DrawingGroup();
            using (var context = drawing.Open()) view.Render(context);

            static IEnumerable<(GlyphRunDrawing Glyph, double MinClipWidth)> Glyphs(Drawing drawing, double clipWidth)
            {
                if (drawing is GlyphRunDrawing glyph && glyph.GlyphRun is not null)
                    yield return (glyph, clipWidth);
                if (drawing is DrawingGroup group)
                {
                    if (group.ClipGeometry is { } clip)
                        clipWidth = Math.Min(clipWidth, clip.Bounds.Width);
                    foreach (var child in group.Children)
                        foreach (var item in Glyphs(child, clipWidth)) yield return item;
                }
            }
            var glyphs = Glyphs(drawing, double.PositiveInfinity).ToArray();
            Assert.NotEmpty(glyphs);
            // Replaying the whole line under each advance clip draws every run repeatedly.
            // Each authored glyph run must be drawn once so its overhanging ink remains intact.
            var drawnText = string.Concat(glyphs.Select(item => item.Glyph.GlyphRun!.Characters.ToString()));
            Assert.Equal(1, drawnText.Count(ch => ch == 'í'));
            Assert.Equal(1, drawnText.Count(ch => ch == 'ü'));
            Assert.All(glyphs, item => Assert.True(item.MinClipWidth > 50,
                $"Glyph ink was clipped to an advance-sized box ({item.MinClipWidth})."));
        }));
    }

    [Fact]
    public async Task Grapheme_crossing_scale_runs_draws_at_leading_scale()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph();
            foreach (var (text, scale) in new[] { ("e", 150), ("\u0301", 50), ("x", 100) })
                paragraph.Runs.Add(new Run(text, RunFormatting.Default with { FontSizePt = 24, CharacterScalePercent = scale }));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));
            var drawing = new DrawingGroup();
            using (var context = drawing.Open()) view.Render(context);
            var pdf = view.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>().ToArray();
            Assert.Contains(pdf, p => p.HorizontalScale == 1.5 && p.Text.Contains('e'));
            Assert.Contains(pdf, p => p.HorizontalScale == 1 && p.Text.Contains('x'));
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Mixed_inline_grapheme_uses_leading_scale_as_one_text_element(bool field)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph();
            foreach (var (text, scale) in new[] { ("e", 150), ("\u0301", 50), ("x", 100) })
                paragraph.Runs.Add(new Run(text, RunFormatting.Default with { FontSizePt = 24, CharacterScalePercent = scale }));
            paragraph.Runs.Add(field
                ? new Run("cached") { FieldKind = RunFieldKind.PageNumber }
                : new Run("\t"));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));
            var drawing = new DrawingGroup();
            using (var context = drawing.Open()) view.Render(context);
            var pdf = view.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>().ToArray();
            Assert.Contains(pdf, p => p.HorizontalScale == 1.5 && p.Text.Contains("e\u0301"));
            Assert.DoesNotContain(pdf, p => p.HorizontalScale == .5 && p.Text.Contains('\u0301'));
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Literal_scale_survives_adjacent_tab_or_field(bool field)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            DocumentView Create(int scale)
            {
                var doc = TextDocument.CreateEmpty();
                doc.Blocks.Clear();
                var paragraph = new Paragraph();
                paragraph.Runs.Add(new Run("aaaa", RunFormatting.Default with { FontSizePt = 12, CharacterScalePercent = scale }));
                paragraph.Runs.Add(field
                    ? new Run("cached", RunFormatting.Default with { FontSizePt = 12 }) { FieldKind = RunFieldKind.PageNumber }
                    : new Run("\t", RunFormatting.Default with { FontSizePt = 12 }));
                paragraph.Runs.Add(new Run("bbbb", RunFormatting.Default with { FontSizePt = 12, CharacterScalePercent = scale }));
                doc.Blocks.Add(paragraph);
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(816, 1056));
                return view;
            }
            double Advance(DocumentView view)
            {
                var a = view.GetPlacedForBlock(0).Where(g => g.Ch == 'a').ToArray();
                return a[1].X - a[0].X;
            }
            var normal = Create(100);
            var scaled = Create(150);
            Assert.Equal(Advance(normal) * 1.5, Advance(scaled), 2);
            var pdf = scaled.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>().ToArray();
            Assert.Contains(pdf, p => p.HorizontalScale == 1.5 && p.Text.Contains('a'));
            Assert.Contains(pdf, p => p.HorizontalScale == 1.5 && p.Text.Contains('b'));
            if (field) Assert.Contains(pdf, p => p.HorizontalScale == 1 && p.Text.Contains('1'));
        }));
    }

    [Fact]
    public async Task Scaled_unicode_wraps_around_floating_image_with_shaped_pdf()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, doc) = CreateView(150, string.Concat(Enumerable.Repeat("café office ", 35)), narrow: true);
            var paragraph = (Paragraph)doc.Blocks[0];
            paragraph.Runs.Add(new Run(string.Empty, RunFormatting.Default)
            {
                Image = new InlineImage([], 70, 90)
                {
                    Wrapping = ImageWrapping.Square, HorizontalOffsetPt = 60,
                    VerticalOffsetPt = 0, HorizontalAnchor = HorizontalAnchor.Column,
                    VerticalAnchor = VerticalAnchor.Paragraph
                }
            });
            view.LoadDocument(doc);
            view.Measure(new Size(800, 4000));
            Assert.NotEmpty(view.FloatingImageRects);
            Assert.True(view.GetPlacedForBlock(0).Where(g => g.Ch == 'é').Select(g => g.Y).Distinct().Count() > 1);
            var pdf = view.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>().ToArray();
            Assert.NotEmpty(pdf);
            Assert.All(pdf, op => Assert.Equal(1.5, op.HorizontalScale));
            Assert.Contains(pdf, op => op.Glyphs is { Count: > 0 });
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
