using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewBidiTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Bidi_pdf_respects_format_revision_display_in_body_and_tables(int depth)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var paragraph = new Paragraph { Formatting = ParagraphFormatting.Default with { Rtl = true } };
            paragraph.Runs.Add(new Run("\u05d0\u05d1 "));
            paragraph.Runs.Add(new Run("ABC") {
                Formatting = RunFormatting.Default with { Bold = true },
                FormatRevision = new FormatRevision(RunFormatting.Default, "Ann", "2024-01-01T00:00:00Z")
            });
            paragraph.Runs.Add(new Run(" \u05d2\u05d3"));
            Block block = paragraph;
            for (var index = 0; index < depth; index++)
            {
                var table = Table.Create(1, 1);
                var cell = table.Rows[0].Cells[0];
                cell.Paragraphs.Clear();
                if (block is Paragraph p) cell.Paragraphs.Add(p);
                else cell.NestedTables.Add((Table)block);
                block = table;
            }
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(block);
            var view = new DocumentView();
            view.LoadDocument(document);
            object? Color()
            {
                view.Measure(new Size(800, 2000));
                return view.BuildPdfContent().Pages.SelectMany(page => page.Ops)
                    .OfType<Free.Shared.Pdf.PdfText>().Single(op => op.Text == "ABC").Color;
            }
            view.ApplyDisplayForReview(ReviewDisplayMode.AllMarkup);
            var marked = Color();
            view.ApplyDisplayForReview(ReviewDisplayMode.NoMarkup);
            Color().Should().NotBe(marked);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Table_cell_bidi_preserves_run_formatting_links_and_review_visibility()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Formatting = ParagraphFormatting.Default with { Rtl = true };
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("\u05d0\u05d1 "));
            paragraph.Runs.Add(new Run("ABC") {
                Formatting = RunFormatting.Default with { Bold = true },
                HyperlinkUrl = "https://example.test/", CommentId = 7
            });
            paragraph.Runs.Add(new Run(" X") { Revision = RevisionKind.Deleted });
            paragraph.Runs.Add(new Run(" \u05d2\u05d3"));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.ApplyDisplayForReview(ReviewDisplayMode.NoMarkup);
            view.Measure(new Size(800, 2000));

            var glyphs = view.BidiPlacementsForTest().ToDictionary(p => p.Offset);
            glyphs[0].X.Should().BeGreaterThan(glyphs[1].X);
            glyphs[3].X.Should().BeLessThan(glyphs[4].X);
            var pages = view.BuildPdfContent().Pages;
            var ops = pages.SelectMany(page => page.Ops).OfType<Free.Shared.Pdf.PdfText>().ToArray();
            ops.Should().Contain(op => op.Text == "ABC" && op.Face == Free.Shared.Pdf.PdfFontFace.Bold && op.Glyphs != null);
            string.Concat(ops.Select(op => op.Text)).Should().NotContain("X");
            pages.SelectMany(page => page.LinkOverlays ?? [])
                .Should().Contain(link => link.Uri == "https://example.test/");
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(ReviewDisplayMode.NoMarkup, RevisionKind.Deleted)]
    [InlineData(ReviewDisplayMode.Original, RevisionKind.Inserted)]
    public async Task Hidden_revisions_do_not_break_bidi_shaping_or_leak_into_pdf(
        ReviewDisplayMode mode, RevisionKind hiddenKind)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var paragraph = new Paragraph { Formatting = ParagraphFormatting.Default with { Rtl = true } };
            paragraph.Runs.Add(new Run("X") { Revision = hiddenKind });
            paragraph.Runs.Add(new Run("\u05d0\u05d1 A"));
            paragraph.Runs.Add(new Run("Z") { Revision = hiddenKind });
            paragraph.Runs.Add(new Run("BC \u05d2\u05d3"));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.ApplyDisplayForReview(mode);
            view.Measure(new Size(800, 2000));

            var glyphs = view.BidiPlacementsForTest().ToDictionary(p => p.Offset);
            glyphs[0].Width.Should().Be(0);
            glyphs[5].Width.Should().Be(0);
            glyphs[1].X.Should().BeGreaterThan(glyphs[2].X);
            glyphs[4].X.Should().BeLessThan(glyphs[6].X);
            view.MoveCaretToBlockForTest(0, 6);
            var caret = view.CaretRectForTest!.Value;
            var hit = view.HitTextOffsetForTest(new Point(glyphs[6].X + glyphs[6].Width * 0.2,
                caret.Y + caret.Height / 2))!.Value;
            hit.Offset.Should().Be(6);
            var pdfText = string.Concat(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)
                .OfType<Free.Shared.Pdf.PdfText>().Select(op => op.Text));
            pdfText.Should().Be("\u05d0\u05d1 ABC \u05d2\u05d3");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Bidi_revisions_keep_visual_order_and_review_export_visibility()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var paragraph = new Paragraph { Formatting = ParagraphFormatting.Default with { Rtl = true } };
            paragraph.Runs.Add(new Run("\u05d0\u05d1 "));
            paragraph.Runs.Add(new Run("ABC") { Revision = RevisionKind.Inserted, RevisionAuthor = "Alice" });
            paragraph.Runs.Add(new Run(" \u05d2\u05d3") { Revision = RevisionKind.Deleted, RevisionAuthor = "Bob" });
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.ApplyDisplayForReview(ReviewDisplayMode.AllMarkup);
            view.Measure(new Size(800, 2000));
            var glyphs = view.BidiPlacementsForTest().ToDictionary(p => p.Offset);
            glyphs.Count.Should().Be(9);
            glyphs[0].X.Should().BeGreaterThan(glyphs[1].X);
            glyphs[3].X.Should().BeLessThan(glyphs[4].X);
            var ops = view.BuildPdfContent().Pages.SelectMany(page => page.Ops)
                .OfType<Free.Shared.Pdf.PdfText>().ToArray();
            ops.Should().Contain(op => op.Text == "ABC");
            ops.Select(op => op.Color).Distinct().Count().Should().BeGreaterThan(1);

            view.ApplyDisplayForReview(ReviewDisplayMode.NoMarkup);
            view.Measure(new Size(800, 2000));
            var visible = string.Concat(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)
                .OfType<Free.Shared.Pdf.PdfText>().Select(op => op.Text));
            visible.Should().Contain("ABC");
            visible.Should().NotContain("\u05d2\u05d3");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Bidi_links_and_comment_anchors_keep_visual_order_and_pdf_links()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var paragraph = new Paragraph { Formatting = ParagraphFormatting.Default with { Rtl = true } };
            paragraph.Runs.Add(new Run("\u05d0\u05d1 "));
            paragraph.Runs.Add(new Run("ABC") { HyperlinkUrl = "https://example.test/", CommentId = 7 });
            paragraph.Runs.Add(new Run(" \u05d2\u05d3"));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));

            var glyphs = view.BidiPlacementsForTest().ToDictionary(p => p.Offset);
            glyphs.Count.Should().Be(9);
            glyphs[0].X.Should().BeGreaterThan(glyphs[1].X);
            glyphs[3].X.Should().BeLessThan(glyphs[4].X);
            view.MoveCaretToBlockForTest(0, 3);
            var caret = view.CaretRectForTest!.Value;
            var hit = view.HitTextOffsetForTest(new Point(glyphs[3].X + glyphs[3].Width * 0.2,
                caret.Y + caret.Height / 2))!.Value;
            hit.Offset.Should().Be(3);
            view.BuildPdfContent().Pages.SelectMany(page => page.LinkOverlays ?? [])
                .Should().Contain(link => link.Uri == "https://example.test/");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Justified_rtl_lines_keep_shaping_and_expand_interword_spaces()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var text = string.Join(" ", Enumerable.Repeat("\u05d0\u05d1 ABC \u05d2\u05d3", 35));
            DocumentView Create(TextAlignment alignment)
            {
                var paragraph = new Paragraph(text)
                {
                    Formatting = ParagraphFormatting.Default with { Rtl = true, Alignment = alignment, AlignmentIsSet = true }
                };
                var document = TextDocument.CreateEmpty();
                document.Blocks.Clear();
                document.Blocks.Add(paragraph);
                var view = new DocumentView();
                view.LoadDocument(document);
                view.Measure(new Size(800, 2000));
                return view;
            }

            var left = Create(TextAlignment.Left).BidiPlacementsForTest().ToDictionary(p => p.Offset);
            var justified = Create(TextAlignment.Justify);
            var glyphs = justified.BidiPlacementsForTest().ToDictionary(p => p.Offset);
            glyphs.Count.Should().Be(text.Length);
            glyphs[0].X.Should().BeGreaterThan(glyphs[1].X);
            glyphs[3].X.Should().BeLessThan(glyphs[4].X);
            glyphs[2].Width.Should().BeGreaterThan(left[2].Width);
            justified.MoveCaretToBlockForTest(0, 0);
            justified.CaretRectForTest!.Value.X.Should().BeApproximately(glyphs[0].X + glyphs[0].Width, 0.1);
            justified.BuildPdfContent().Pages.SelectMany(page => page.Ops)
                .OfType<Free.Shared.Pdf.PdfText>().Should().NotBeEmpty();
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Exact_row_bidi_layout_retains_source_and_exports_clipped_text()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            const string text = "\u05d0\u05d1 ABC \u05d2\u05d3";
            var table = Table.Create(1, 1);
            table.Rows[0].HeightPt = 8;
            table.Rows[0].HeightRule = TableRowHeightRule.Exact;
            table.Rows[0].Cells[0] = new TableCell(text);
            table.Rows[0].Cells[0].Paragraphs[0].Formatting = ParagraphFormatting.Default with { Rtl = true };
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            view.BidiPlacementsForTest().Should().NotBeEmpty();
            var clips = view.BuildPdfContent().Pages.SelectMany(page => page.Ops)
                .OfType<Free.Shared.Pdf.PdfClipGroup>().ToArray();
            clips.Should().NotBeEmpty();
            clips.Should().OnlyContain(clip => clip.Height <= 8);
            clips.SelectMany(clip => clip.Ops).OfType<Free.Shared.Pdf.PdfText>().Should().NotBeEmpty();
            table.Rows[0].Cells[0].PlainText.Should().Be(text);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public void Bidi_screen_draw_applies_the_placed_clip()
    {
        // The headless drawing stub cannot capture pixels; pin the separate bidi draw pass.
        var source = System.IO.File.ReadAllText(System.IO.Path.Combine(
            TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx"),
            "freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs"));
        var compact = new string(source.Where(c => !char.IsWhiteSpace(c)).ToArray());
        var bidiPass = compact.Split("if(pc.BidiLayoutis{}layout)", StringSplitOptions.None)[1];
        var cellClip = bidiPass.IndexOf("context.PushClip(cellClip)", StringComparison.Ordinal);
        var transform = bidiPass.IndexOf("PushCellTextTransform(context,pc)", StringComparison.Ordinal);
        var paintClip = bidiPass.IndexOf("context.PushClip(newRect(0,pc.Y+clip.Top,Bounds.Width,Math.Max(0,clip.Bottom-clip.Top)))", StringComparison.Ordinal);
        var draw = bidiPass.IndexOf("DrawBidiWithEffects(context,layout,newPoint(pc.X+pc.BidiOriginOffset,pc.Y))", StringComparison.Ordinal);
        cellClip.Should().BeGreaterThanOrEqualTo(0);
        transform.Should().BeGreaterThan(cellClip);
        paintClip.Should().BeGreaterThan(transform);
        draw.Should().BeGreaterThan(paintClip);
    }

    [Fact]
    public async Task Arrow_keys_follow_visual_order_in_rtl_text()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var paragraph = new Paragraph("\u05d0\u05d1\u05d2")
            {
                Formatting = ParagraphFormatting.Default with { Rtl = true }
            };
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            view.MoveCaretToBlockForTest(0, 1);
            var initial = view.CaretRectForTest!.Value.X;
            view.MoveCaret(1, false);
            view.CaretRectForTest!.Value.X.Should().BeGreaterThan(initial);
            view.MoveCaret(-1, false);
            view.CaretRectForTest!.Value.X.Should().BeApproximately(initial, 0.1);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Table_cell_bidi_text_keeps_visual_order_and_logical_hit_offsets()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var cell = new TableCell("\u05d0\u05d1 ABC \u05d2\u05d3");
            cell.Paragraphs[0].Formatting = ParagraphFormatting.Default with { Rtl = true };
            var row = new TableRow();
            row.Cells.Add(cell);
            var table = new Table();
            table.Rows.Add(row);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            var glyphs = view.BidiPlacementsForTest().ToDictionary(p => p.Offset);
            glyphs.Count.Should().Be(9);
            glyphs[0].X.Should().BeGreaterThan(glyphs[1].X);
            glyphs[3].X.Should().BeLessThan(glyphs[4].X);
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 0, 0, 0, 0, 0);
            var caret = view.CaretRectForTest!.Value;
            caret.X.Should().BeApproximately(glyphs[0].X + glyphs[0].Width, 0.1);
            var hit = view.HitTextOffsetForTest(new Point(glyphs[0].X + glyphs[0].Width * 0.2,
                caret.Y + caret.Height / 2))!.Value;
            hit.CellOffset.Should().Be(1);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Bidi_layout_preserves_direction_across_formatting_runs()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var paragraph = new Paragraph { Formatting = ParagraphFormatting.Default with { Rtl = true } };
            paragraph.Runs.Add(new Run("\u05d0\u05d1 "));
            paragraph.Runs.Add(new Run("ABC") { Formatting = RunFormatting.Default with { Bold = true } });
            paragraph.Runs.Add(new Run(" \u05d2\u05d3"));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            var glyphs = view.BidiPlacementsForTest().ToDictionary(p => p.Offset);
            glyphs.Count.Should().Be(9);
            glyphs[0].X.Should().BeGreaterThan(glyphs[1].X);
            glyphs[3].X.Should().BeLessThan(glyphs[4].X);
            glyphs[7].X.Should().BeGreaterThan(glyphs[8].X);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Rtl_paragraph_places_mixed_direction_text_and_hits_logical_offsets()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var paragraph = new Paragraph("\u05d0\u05d1\u05d2 ABC \u05d3\u05d4")
            {
                Formatting = ParagraphFormatting.Default with { Rtl = true }
            };
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            var glyphs = view.BidiPlacementsForTest().ToDictionary(p => p.Offset);
            glyphs.Count.Should().Be(10);
            glyphs[0].Rtl.Should().BeTrue();
            glyphs[0].X.Should().BeGreaterThan(glyphs[1].X);
            glyphs[1].X.Should().BeGreaterThan(glyphs[2].X);
            glyphs[4].Rtl.Should().BeFalse();
            glyphs[4].X.Should().BeLessThan(glyphs[5].X);
            view.MoveCaretToBlockForTest(0, 0);
            var caret = view.CaretRectForTest!.Value;
            caret.X.Should().BeApproximately(glyphs[0].X + glyphs[0].Width, 0.1);
            var hit = view.HitTextOffsetForTest(new Point(glyphs[0].X + glyphs[0].Width * 0.2,
                caret.Y + caret.Height / 2))!.Value;
            hit.Offset.Should().Be(1);
        });
        ran.Should().BeTrue();
    }
}
