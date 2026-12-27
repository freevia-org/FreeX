using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

/// <summary>
/// Tests for AV-COL: multi-column body text layout in the Avalonia DocumentView.
/// Verifies snaking columns (newspaper/Word-default), column bands, column rule geometry,
/// and the single-column regression guard.
/// </summary>
public sealed class DocumentViewColumnLayoutTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    // Delegates to the shared helper: the local copy this replaced swallowed ASSERTION failures too,
    // so every "if (!ran) return;" below turned a failing assertion into a silently passing test.
    private static Task<bool> OnUiThread(Action action) => HeadlessUiThread.Run(action);

    [Fact]
    public async Task Ruler_UsesEffectiveStyleAndNumberingIndents()
    {
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Styles["Inset"] = new DocumentStyle
            {
                Id = "Inset", Name = "Inset",
                Paragraph = ParagraphFormatting.Default with
                { IndentLeftPt = 24, IndentLeftIsSet = true, IndentRightPt = 12, IndentRightIsSet = true }
            };
            doc.Blocks.Add(new Paragraph("List")
            {
                StyleId = "Inset",
                Formatting = ParagraphFormatting.Default with
                { ListKind = ListKind.Number, ListLevelIndentLeftPt = 48, ListLevelFirstLineIndentPt = -18 }
            });
            var view = new DocumentView();
            view.LoadDocument(doc);
            var formatting = view.RulerFormattingForTest;
            Assert.Equal(48, formatting.IndentLeftPt);
            Assert.Equal(12, formatting.IndentRightPt);
            Assert.Equal(-18, formatting.FirstLineIndentPt);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task ColumnInk_IncludesEveryRubyBaseGlyph()
    {
        var ran = await OnUiThread(() =>
        {
            var ruby = new RubyAnnotation { Alignment = RubyAlignment.Left, PhoneticSizeHalfPoints = 8 };
            ruby.BaseFragments.Add(new RubyTextFragment("WIDEBASE", RunFormatting.Default));
            ruby.PhoneticFragments.Add(new RubyTextFragment("x", RunFormatting.Default));
            var doc = DocWith(new PageSettings { ColumnCount = 2 }, 0);
            var paragraph = new Paragraph { Formatting = ParagraphFormatting.Default with { IndentLeftPt = -30 } };
            paragraph.Runs.Add(Run.FromRuby(ruby));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            var glyphs = view.BodyPaintClipsForTest.Where(g => g.Block == 0).ToArray();
            Assert.True(glyphs.Length > 1);
            Assert.True(view.ColumnInkDipForTest().Right >= glyphs.Max(g => g.X + g.Width));
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ColumnInk_ExcludesInvisibleTrailingText(bool deleted)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWith(new PageSettings { ColumnCount = 2 }, 0);
            var paragraph = new Paragraph("Visible");
            var invisible = new Run(" LONGHIDDENTEXT");
            if (deleted) invisible.Revision = RevisionKind.Deleted;
            else invisible.Formatting = invisible.Formatting with { Hidden = true };
            paragraph.Runs.Add(invisible);
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.ApplyDisplayForReview(ReviewDisplayMode.NoMarkup);
            view.Measure(new Size(900, 4000));
            var visibleDoc = DocWith(new PageSettings { ColumnCount = 2 }, 0);
            visibleDoc.Blocks.Add(new Paragraph("Visible"));
            var visibleView = new DocumentView();
            visibleView.LoadDocument(visibleDoc);
            visibleView.ApplyDisplayForReview(ReviewDisplayMode.NoMarkup);
            visibleView.Measure(new Size(900, 4000));
            var actual = view.ColumnInkDipForTest();
            var expected = visibleView.ColumnInkDipForTest();
            Assert.Equal(expected.Left, actual.Left, 3);
            Assert.Equal(expected.Right, actual.Right, 3);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Outdent_ClipsPaintAndLinksToPhysicalPageWithoutChangingWrapWidth()
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWith(new PageSettings { ColumnCount = 2, ColumnSpacingPt = 36 }, 0);
            var paragraph = new Paragraph
            {
                Formatting = ParagraphFormatting.Default with { IndentLeftPt = -120, IndentRightPt = 120 }
            };
            paragraph.Runs.Add(new Run(string.Join(" ", Enumerable.Repeat("sample", 60)))
            { HyperlinkUrl = "https://example.test/" });
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            var glyphs = view.BodyPaintClipsForTest.Where(g => g.Block == 0).ToArray();
            Assert.NotEmpty(glyphs);
            var clipped = glyphs.First(g => g.Clip.HasValue && g.X + g.Width < g.Clip.Value.Left);
            Assert.False(view.HitHyperlinkForTest(new Point(clipped.X + clipped.Width / 2, clipped.Y + 1)));
            Assert.True(glyphs.Select(g => g.Y).Distinct().Count() > 1);

            // Moving the same total indent from one edge to the other must not
            // shrink the line budget to the physical page's paint clip.
            var control = DocWith(new PageSettings { ColumnCount = 2, ColumnSpacingPt = 36 }, 0);
            var controlParagraph = new Paragraph
            {
                Formatting = ParagraphFormatting.Default with { IndentLeftPt = 0, IndentRightPt = 0 }
            };
            controlParagraph.Runs.Add(new Run(paragraph.PlainText) { HyperlinkUrl = "https://example.test/" });
            control.Blocks.Add(controlParagraph);
            var controlView = new DocumentView();
            controlView.LoadDocument(control);
            controlView.Measure(new Size(900, 4000));
            var counts = glyphs.GroupBy(g => g.Y).Select(g => g.Count()).ToArray();
            var controlCounts = controlView.BodyPaintClipsForTest.Where(g => g.Block == 0)
                .GroupBy(g => g.Y).Select(g => g.Count()).ToArray();
            Assert.Equal(controlCounts, counts);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task AdjacentShortOutdents_DoNotClipInkToNominalEdgesOrGutter()
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWith(new PageSettings { ColumnCount = 2, ColumnSpacingPt = 24 }, 0);
            var paragraph = new Paragraph
            {
                Formatting = ParagraphFormatting.Default with { IndentLeftPt = -30, IndentRightPt = -30 }
            };
            paragraph.Runs.Add(new Run("Left", RunFormatting.Default with { Italic = true }));
            paragraph.Runs.Add(Run.ColumnBreak());
            paragraph.Runs.Add(new Run("Right"));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            var glyphs = view.BodyPaintClipsForTest.Where(g => g.Block == 0 && g.Clip.HasValue).ToArray();
            var left = glyphs.First(g => g.X < view.LayoutColumnBand(1).Left);
            var right = glyphs.First(g => g.X >= view.LayoutColumnBand(1).Left - 40);
            Assert.Equal(left.Clip!.Value, right.Clip!.Value);
            Assert.True(left.Clip.Value.Left < view.LayoutColumnBand(0).Left);
            Assert.True(right.Clip.Value.Right > view.LayoutColumnBand(1).Left + view.LayoutColumnBand(1).Width);
        });
        Assert.True(ran);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Builds a document with the given PageSettings and fills it with <paramref name="paragraphs"/>
    /// short paragraphs of body text so that enough lines exist to fill column 1 and snake into column 2.
    /// </summary>
    private static TextDocument DocWith(PageSettings page, int paragraphs = 60)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        for (var i = 0; i < paragraphs; i++)
            doc.Blocks.Add(new Paragraph($"Line {i + 1} body text here goes some words."));
        doc.Page.WidthPt         = page.WidthPt         > 0 ? page.WidthPt         : 612;
        doc.Page.HeightPt        = page.HeightPt        > 0 ? page.HeightPt        : 792;
        doc.Page.MarginLeftPt    = page.MarginLeftPt    > 0 ? page.MarginLeftPt    : 72;
        doc.Page.MarginRightPt   = page.MarginRightPt   > 0 ? page.MarginRightPt   : 72;
        doc.Page.MarginTopPt     = page.MarginTopPt     > 0 ? page.MarginTopPt     : 72;
        doc.Page.MarginBottomPt  = page.MarginBottomPt  > 0 ? page.MarginBottomPt  : 72;
        doc.Page.ColumnCount        = page.ColumnCount;
        doc.Page.ColumnSpacingPt    = page.ColumnSpacingPt > 0 ? page.ColumnSpacingPt : 36;
        doc.Page.ColumnWidthsPt     = page.ColumnWidthsPt;
        doc.Page.ColumnGapsPt       = page.ColumnGapsPt;
        doc.Page.ColumnsLineBetween = page.ColumnsLineBetween;
        return doc;
    }

    // ── Test 1: ColumnCount=1 — single column, regression guard ────────────────────────────────────

    [Fact]
    public async Task SingleColumn_layout_is_unchanged()
    {
        int colCount = -1;
        double colWidth = -1, colGap = -1;
        int glyphCount = 0;
        (double Left, double Width) band0 = default;

        var ran = await OnUiThread(() =>
        {
            var doc = DocWith(new PageSettings { ColumnCount = 1 }, 5);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            colCount  = view.LayoutColumnCount;
            colWidth  = view.LayoutColumnWidth;
            colGap    = view.LayoutColumnGap;
            band0     = view.LayoutColumnBand(0);
            glyphCount = view.PlacedGlyphCount;
        });

        if (!ran) return;

        colCount.Should().Be(1, "ColumnCount=1 should use single-column path");
        colGap.Should().Be(0, "single-column layout has no gap");
        glyphCount.Should().BeGreaterThan(0, "glyphs must be placed");
        // All glyphs should start at or after contentLeft (band0.Left).
        band0.Left.Should().BeGreaterThan(0);
        band0.Width.Should().BeGreaterThan(100);
    }

    // ── Test 2: ColumnCount=2 — column geometry is correct ─────────────────────────────────────────

    [Fact]
    public async Task TwoColumn_layout_computes_correct_column_geometry()
    {
        int colCount = -1;
        double colWidth = -1, colGap = -1;
        (double Left, double Width) band0 = default;
        (double Left, double Width) band1 = default;

        var ran = await OnUiThread(() =>
        {
            // 8.5"×11" page, 1" margins each side → content width = 6.5" = 468 pt.
            // Gap = 36 pt. colWidth = (468 - 36) / 2 = 216 pt each.
            var doc = DocWith(new PageSettings
            {
                WidthPt = 612, HeightPt = 792,
                MarginLeftPt = 72, MarginRightPt = 72,
                MarginTopPt = 72, MarginBottomPt = 72,
                ColumnCount = 2,
                ColumnSpacingPt = 36,
            }, 5);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            colCount = view.LayoutColumnCount;
            colWidth = view.LayoutColumnWidth;
            colGap   = view.LayoutColumnGap;
            band0    = view.LayoutColumnBand(0);
            band1    = view.LayoutColumnBand(1);
        });

        if (!ran) return;

        colCount.Should().Be(2);

        // Gap must be positive (36 pt × 96/72 dip/pt = 48 dip).
        colGap.Should().BeApproximately(48.0, 2.0, "gap should be 36 pt converted to DIP");

        // Column widths must be positive and approximately equal.
        colWidth.Should().BeGreaterThan(0);
        band0.Width.Should().BeApproximately(colWidth, 1.0);
        band1.Width.Should().BeApproximately(colWidth, 1.0);

        // Band 1 starts where band 0 ends + gap.
        band1.Left.Should().BeApproximately(band0.Left + band0.Width + colGap, 2.0,
            "col1 left = col0 left + colWidth + gap");

        // The two bands must not overlap.
        band1.Left.Should().BeGreaterThan(band0.Left + band0.Width - 1.0,
            "column bands must not overlap");
    }

    // ── Test 3: Content snakes — col1 starts near top of page after col0 fills ──────────────────────

    [Fact]
    public async Task TwoColumn_content_snakes_from_col1_to_col2()
    {
        (double Left, double Width) band0 = default;
        (double Left, double Width) band1 = default;
        bool hasCol0Glyphs = false;
        bool hasCol1Glyphs = false;
        // Snaking verification: the minimum Y of col1 glyphs on page 0 should be close to
        // the minimum Y of col0 glyphs on page 0 (both start near the top margin).
        // If content did NOT snake, col1 on page 0 would be empty OR would have a much higher
        // minimum Y than col0's minimum (it would appear below col0 rather than beside it).
        double minYCol0 = double.MaxValue;
        double minYCol1 = double.MaxValue;
        // PageTop for page 0: DeskPadding (24) + 0*(pageH+pageGap) = 24.
        // marginTopDip ≈ 36 * 96/72 = 48, so first line top ≈ 24 + 48 = 72.
        // We check that col1 starts within 2 line-heights (≈30 DIP) of col0's start.
        const double PageTop = 24.0; // DeskPadding
        const double PageH = 720.0 * (96.0 / 72.0); // ≈ 960 DIP

        var ran = await OnUiThread(() =>
        {
            // A tall page with many paragraphs forces content to snake.
            var doc = DocWith(new PageSettings
            {
                WidthPt = 360, HeightPt = 720,
                MarginLeftPt = 36, MarginRightPt = 36,
                MarginTopPt = 36, MarginBottomPt = 36,
                ColumnCount = 2,
                ColumnSpacingPt = 18,
            }, paragraphs: 80);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(600, 8000));

            band0 = view.LayoutColumnBand(0);
            band1 = view.LayoutColumnBand(1);

            const double tol = 2.0;

            for (var bi = 0; bi < view.BlockCount; bi++)
            {
                foreach (var g in view.GetPlacedForBlock(bi))
                {
                    // Only examine glyphs on page 0 (Y in [PageTop, PageTop + PageH]).
                    if (g.Y < PageTop || g.Y > PageTop + PageH) continue;

                    if (g.X >= band0.Left - tol && g.X < band0.Left + band0.Width + tol)
                    {
                        hasCol0Glyphs = true;
                        if (g.Y < minYCol0) minYCol0 = g.Y;
                    }
                    else if (g.X >= band1.Left - tol && g.X < band1.Left + band1.Width + tol)
                    {
                        hasCol1Glyphs = true;
                        if (g.Y < minYCol1) minYCol1 = g.Y;
                    }
                }
            }
        });

        if (!ran) return;

        hasCol0Glyphs.Should().BeTrue("glyphs must land in column 0 on page 0");
        hasCol1Glyphs.Should().BeTrue("enough content to snake into column 1 on page 0");

        // Both columns start near the top margin (snaking = newspaper columns start at top).
        // Col1's min Y should be close to col0's min Y (both start at the top margin of page 0).
        // If snaking were broken and content simply flowed underneath col0, col1 min Y
        // would be much higher than col0 min Y.
        var yDiff = Math.Abs(minYCol1 - minYCol0);
        yDiff.Should().BeLessThan(50,
            "column 1 should start near the top of the page (snaking), " +
            $"but col0 starts at Y={minYCol0:F1} and col1 starts at Y={minYCol1:F1}");
    }

    [Fact]
    public async Task TwoColumn_overflow_discards_trailing_paragraph_spacing_before_next_column()
    {
        (double Left, double Width) band0 = default;
        (double Left, double Width) band1 = default;
        double minYCol0 = double.MaxValue;
        double minYCol1 = double.MaxValue;

        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.WidthPt = 612;
            doc.Page.HeightPt = 136;
            doc.Page.MarginLeftPt = 72;
            doc.Page.MarginRightPt = 72;
            doc.Page.MarginTopPt = 36;
            doc.Page.MarginBottomPt = 36;
            doc.Page.ColumnCount = 2;
            doc.Page.ColumnSpacingPt = 36;

            for (var i = 1; i <= 12; i++)
            {
                var paragraph = new Paragraph($"Column paragraph {i}.")
                {
                    Formatting = ParagraphFormatting.Default with { SpaceAfterPt = 8, SpaceAfterIsSet = true }
                };
                doc.Blocks.Add(paragraph);
            }

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 800));
            band0 = view.LayoutColumnBand(0);
            band1 = view.LayoutColumnBand(1);

            for (var blockIndex = 0; blockIndex < view.BlockCount; blockIndex++)
            {
                foreach (var glyph in view.GetPlacedForBlock(blockIndex))
                {
                    if (glyph.X >= band0.Left - 2 && glyph.X < band0.Left + band0.Width + 2)
                        minYCol0 = Math.Min(minYCol0, glyph.Y);
                    else if (glyph.X >= band1.Left - 2 && glyph.X < band1.Left + band1.Width + 2)
                        minYCol1 = Math.Min(minYCol1, glyph.Y);
                }
            }
        });

        if (!ran) return;

        minYCol0.Should().BeLessThan(double.MaxValue);
        minYCol1.Should().BeLessThan(double.MaxValue);
        minYCol1.Should().BeApproximately(minYCol0, 0.5,
            "trailing paragraph spacing must not offset the first line in the next column");
    }

    [Fact]
    public async Task Manual_column_break_advances_following_content_to_second_column()
    {
        (double Left, double Width) secondBand = default;
        double targetX = double.NaN;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.ColumnCount = 2;
            doc.Page.ColumnSpacingPt = 36;
            doc.Blocks.Add(new Paragraph("first column"));
            doc.Blocks.Add(DocumentOps.CreateColumnBreak());
            doc.Blocks.Add(new Paragraph("second column"));

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            secondBand = view.LayoutColumnBand(1);
            targetX = view.GetPlacedForBlock(2).First().X;
        });

        if (!ran) return;

        targetX.Should().BeInRange(secondBand.Left - 2, secondBand.Left + secondBand.Width + 2);
    }

    [Fact]
    public async Task Manual_column_break_in_one_column_advances_to_next_page()
    {
        var pageCount = 0;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.ColumnCount = 1;
            doc.Blocks.Add(new Paragraph("first page"));
            doc.Blocks.Add(DocumentOps.CreateColumnBreak());
            doc.Blocks.Add(new Paragraph("second page"));

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            pageCount = view.PageCount;
        });

        if (!ran) return;

        pageCount.Should().BeGreaterThanOrEqualTo(2);
    }

    // R132: an omitted w:widowControl must split like an explicit off token -- Word's widowControl
    // guards only a stranded first/last line and never moves a whole paragraph as one unit. This was
    // skipped while the keep-together decision lived inline here and produced a page carrying only the
    // watermark and the page border; DocumentParagraphPaginationPlanner.ShouldKeepParagraphTogether
    // now makes the omitted case splittable without that blank-page emission, and the sibling
    // watermark-on-every-page export test passes alongside it.
    [Fact]
    public async Task Omitted_widow_control_allows_an_ordinary_wrapped_paragraph_to_split_like_explicit_off()
    {
        // Word's widowControl only guards a single stranded first/last LINE; it never forces a whole
        // paragraph to move as one unbreakable unit. An omitted (default) w:widowControl token must
        // therefore render the SAME as an explicit off token — both allow the paragraph to split at a
        // page boundary — or long default-formatted paragraphs get pushed wholesale to the next page.
        double[] explicitOffY = [];
        double[] defaultPolicyY = [];
        var ran = await OnUiThread(() =>
        {
            static TextDocument BuildDocument(bool explicitWidowOff)
            {
                var doc = TextDocument.CreateEmpty();
                doc.Blocks.Clear();
                doc.Page.WidthPt = 360;
                doc.Page.HeightPt = 216;
                doc.Page.MarginLeftPt = 36;
                doc.Page.MarginRightPt = 36;
                doc.Page.MarginTopPt = 36;
                doc.Page.MarginBottomPt = 36;

                for (var index = 0; index < 8; index++)
                    doc.Blocks.Add(new Paragraph($"Filler paragraph {index + 1}."));

                var formatting = ParagraphFormatting.Default;
                if (explicitWidowOff)
                    formatting = formatting with { WidowControl = false, WidowControlIsSet = true };
                doc.Blocks.Add(new Paragraph(
                    "A wrapped paragraph that has enough words to span several measured lines and must " +
                    "move as one unit when Word's default widow control is active at a page boundary.")
                {
                    Formatting = formatting
                });
                return doc;
            }

            var explicitOffView = new DocumentView();
            explicitOffView.LoadDocument(BuildDocument(explicitWidowOff: true));
            explicitOffView.Measure(new Size(600, 3000));
            explicitOffY = explicitOffView.GetPlacedForBlock(8).Select(glyph => glyph.Y).Distinct().ToArray();

            var defaultPolicyView = new DocumentView();
            defaultPolicyView.LoadDocument(BuildDocument(explicitWidowOff: false));
            defaultPolicyView.Measure(new Size(600, 3000));
            defaultPolicyY = defaultPolicyView.GetPlacedForBlock(8).Select(glyph => glyph.Y).Distinct().ToArray();
        });

        if (!ran) return;

        (explicitOffY.Max() - explicitOffY.Min()).Should().BeGreaterThan(150,
            "an explicit w:widowControl=0 token permits the paragraph to split at this boundary");
        (defaultPolicyY.Max() - defaultPolicyY.Min()).Should().BeGreaterThan(150,
            "the default (omitted) widowControl token must permit the same split as explicit off — " +
            "widowControl never forces a whole paragraph to stay together");
    }

    [Fact]
    public async Task Explicit_widow_control_on_paginates_the_same_as_the_omitted_default()
    {
        // Word treats an omitted w:widowControl as on, so an explicit on token must paginate exactly
        // like the omitted default: both apply the two-line widow/orphan guard and neither holds the
        // whole paragraph together the way keep-lines-together does.
        double[] explicitOnY = [];
        double[] omittedY = [];
        var ran = await OnUiThread(() =>
        {
            static double[] LineYs(ParagraphFormatting formatting)
            {
                var doc = TextDocument.CreateEmpty();
                doc.Blocks.Clear();
                doc.Page.WidthPt = 360;
                doc.Page.HeightPt = 216;
                doc.Page.MarginLeftPt = 36;
                doc.Page.MarginRightPt = 36;
                doc.Page.MarginTopPt = 36;
                doc.Page.MarginBottomPt = 36;

                for (var index = 0; index < 8; index++)
                    doc.Blocks.Add(new Paragraph($"Filler paragraph {index + 1}."));

                doc.Blocks.Add(new Paragraph(
                    "A wrapped paragraph that has enough words to span several measured lines and must " +
                    "move as one unit when Word's default widow control is active at a page boundary.")
                {
                    Formatting = formatting
                });

                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(600, 3000));
                return view.GetPlacedForBlock(8).Select(glyph => glyph.Y).Distinct().OrderBy(y => y).ToArray();
            }

            explicitOnY = LineYs(ParagraphFormatting.Default with { WidowControl = true, WidowControlIsSet = true });
            omittedY = LineYs(ParagraphFormatting.Default);
        });

        if (!ran) return;

        explicitOnY.Should().Equal(omittedY);
    }

    [Theory]
    [InlineData(0, false, false)]
    [InlineData(18, false, false)]
    [InlineData(-18, false, false)]
    [InlineData(18, true, false)]
    [InlineData(-18, true, false)]
    [InlineData(18, false, true)]
    [InlineData(-18, true, true)]
    public async Task Default_widow_control_never_strands_a_single_line_at_a_page_boundary(
        double firstLineIndent, bool tabbed, bool equation)
    {
        // Word's default widow/orphan control (omitted w:widowControl) never leaves one line of a
        // paragraph alone at the bottom (orphan) or top (widow) of a page. Sweep the amount of filler
        // ahead of a multi-line paragraph until widow-control-off strands a single line, then require
        // the default policy to keep at least two lines on each side of that same boundary.
        var strandedWithoutWidowControl = false;
        int[] defaultLinesPerPage = [];
        var ran = await OnUiThread(() =>
        {
            int[] LinesPerPage(int fillerCount, int extraSpacing, ParagraphFormatting formatting)
            {
                var doc = TextDocument.CreateEmpty();
                doc.Blocks.Clear();
                doc.Page.WidthPt = 360;
                doc.Page.HeightPt = 216;
                doc.Page.MarginLeftPt = 36;
                doc.Page.MarginRightPt = 36;
                doc.Page.MarginTopPt = 36;
                doc.Page.MarginBottomPt = 36;

                for (var index = 0; index < fillerCount; index++)
                    doc.Blocks.Add(new Paragraph($"Filler paragraph {index + 1}.")
                    {
                        Formatting = index == fillerCount - 1
                            ? ParagraphFormatting.Default with { SpaceAfterPt = extraSpacing, SpaceAfterIsSet = true }
                            : ParagraphFormatting.Default
                    });

                var sample = tabbed
                    ? "Widow\t12.34\t56.78 and orphan control keeps two lines together on both sides of a break."
                    : "Widow and orphan control keeps two lines together on both sides of a break.";
                var paragraph = new Paragraph(string.Join(" ", Enumerable.Repeat(sample, 4)))
                {
                    Formatting = formatting
                };
                if (equation)
                    paragraph.Runs.Insert(0, Run.FromEquation(new Equation([MathRun.Fraction("a", "b")])));
                doc.Blocks.Add(paragraph);

                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(600, 3000));
                var ys = view.GetPlacedForBlock(fillerCount).Select(glyph => glyph.Y).Distinct().OrderBy(y => y).ToArray();
                var groups = new List<int> { 1 };
                for (var index = 1; index < ys.Length; index++)
                {
                    if (ys[index] - ys[index - 1] > 60)
                        groups.Add(1);
                    else
                        groups[^1]++;
                }
                return [.. groups];
            }

            var formatting = ParagraphFormatting.Default with
            {
                IndentLeftPt = 24, FirstLineIndentPt = firstLineIndent,
                TabStops = [new TabStop(90, TabStopAlignment.Right), new TabStop(150, TabStopAlignment.Decimal)]
            };
            var widowOff = formatting with { WidowControl = false, WidowControlIsSet = true };
            for (var fillerCount = 1; fillerCount < 16; fillerCount++)
            {
                for (var spacing = 0; spacing < (tabbed || equation ? 14 : 1); spacing += 2)
                {
                    var offPages = LinesPerPage(fillerCount, spacing, widowOff);
                    if (offPages.Length >= 2 && offPages.Any(lines => lines == 1))
                    {
                        strandedWithoutWidowControl = true;
                        defaultLinesPerPage = LinesPerPage(fillerCount, spacing, formatting);
                        break;
                    }
                }
                if (strandedWithoutWidowControl) break;
            }
        });

        if (!ran) return;

        strandedWithoutWidowControl.Should().BeTrue("the sweep must reach a boundary that strands one line without widow control");
        defaultLinesPerPage.Should().OnlyContain(lines => lines >= 2,
            "default widow/orphan control never leaves a single line of the paragraph alone on a page");
    }

    [Fact]
    public async Task Widow_control_replans_at_later_pages_of_a_long_paragraph()
    {
        int[] controlled = [];
        var found = false;
        var ran = await OnUiThread(() =>
        {
            static int[] LinesPerPage(int words, bool widow)
            {
                var doc = TextDocument.CreateEmpty();
                doc.Blocks.Clear();
                doc.Page.WidthPt = 360;
                doc.Page.HeightPt = 216;
                doc.Page.MarginLeftPt = doc.Page.MarginRightPt = 36;
                doc.Page.MarginTopPt = doc.Page.MarginBottomPt = 36;
                doc.Blocks.Add(new Paragraph(string.Join(" ", Enumerable.Repeat("layout", words)))
                {
                    Formatting = ParagraphFormatting.Default with { WidowControl = widow, WidowControlIsSet = true }
                });
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(600, 3000));
                var ys = view.GetPlacedForBlock(0).Select(glyph => glyph.Y).Distinct().OrderBy(y => y).ToArray();
                var groups = new List<int>();
                for (var index = 0; index < ys.Length; index++)
                {
                    if (index == 0 || ys[index] - ys[index - 1] > 60)
                        groups.Add(0);
                    groups[^1]++;
                }
                return [.. groups];
            }

            for (var words = 50; words <= 250; words += 2)
            {
                var unguarded = LinesPerPage(words, false);
                if (unguarded.Length < 3 || unguarded[^1] != 1)
                    continue;
                found = true;
                controlled = LinesPerPage(words, true);
                break;
            }
        });

        if (!ran) return;
        found.Should().BeTrue("the sweep should reach a one-line final page");
        controlled.Should().HaveCountGreaterThanOrEqualTo(3);
        controlled.Should().OnlyContain(lines => lines >= 2);
    }

    // R137: KeepWithNext must keep a heading and its following body paragraph on the same page.
    // WPF maps Paragraph.KeepWithNext straight onto FlowDocument's own Paragraph.KeepWithNext, so the
    // framework's built-in pagination engine never lets a page break fall between the two. This custom
    // Avalonia paginator has no such native primitive and previously ignored the flag entirely, so a
    // heading with KeepWithNext set could be the last content on a page while its body paragraph
    // started on the next page -- the exact shell divergence this finding reports.
    [Fact]
    public async Task KeepWithNext_moves_the_whole_heading_to_the_next_page_with_its_body_paragraph()
    {
        double headingBottomY = double.NaN;
        double bodyTopY = double.NaN;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.WidthPt = 360;
            doc.Page.HeightPt = 216;
            doc.Page.MarginLeftPt = 36;
            doc.Page.MarginRightPt = 36;
            doc.Page.MarginTopPt = 36;
            doc.Page.MarginBottomPt = 36;

            for (var index = 0; index < 8; index++)
                doc.Blocks.Add(new Paragraph($"Filler paragraph {index + 1}."));

            var headingIndex = doc.Blocks.Count;
            doc.Blocks.Add(new Paragraph("A short heading.")
            {
                Formatting = ParagraphFormatting.Default with { KeepWithNext = true }
            });
            var bodyIndex = doc.Blocks.Count;
            doc.Blocks.Add(new Paragraph(
                "A wrapped paragraph that has enough words to span several measured lines and must " +
                "move as one unit at a page boundary.")
            {
                // Stated explicitly rather than leaning on the widow-control default: Word's widow
                // control guards a stranded line, it does not hold a paragraph together, so an
                // omitted token lets this paragraph split and the pair would stop isolating
                // KeepWithNext. Keep-lines-together is the setting that actually means "one unit".
                Formatting = ParagraphFormatting.Default with { KeepLinesTogether = true }
            });

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(600, 3000));

            headingBottomY = view.GetPlacedForBlock(headingIndex).Select(glyph => glyph.Y).Max();
            bodyTopY = view.GetPlacedForBlock(bodyIndex).Select(glyph => glyph.Y).Min();
        });

        if (!ran) return;

        (bodyTopY - headingBottomY).Should().BeLessThan(60,
            "KeepWithNext must carry the whole heading paragraph onto the same page as the body " +
            "paragraph that follows it, so the two are adjacent lines rather than separated by a " +
            "page break's margin gap");
    }

    [Fact]
    public async Task KeepWithNext_reserves_the_entire_heading_chain()
    {
        var gaps = new List<double>();
        var ran = await OnUiThread(() =>
        {
            for (var fillers = 6; fillers <= 10; fillers++)
            {
                var doc = TextDocument.CreateEmpty();
                doc.Blocks.Clear();
                doc.Page.WidthPt = 360;
                doc.Page.HeightPt = 216;
                doc.Page.MarginLeftPt = doc.Page.MarginRightPt = 36;
                doc.Page.MarginTopPt = doc.Page.MarginBottomPt = 36;
                for (var index = 0; index < fillers; index++)
                    doc.Blocks.Add(new Paragraph($"Filler paragraph {index + 1}."));

                var first = doc.Blocks.Count;
                doc.Blocks.Add(new Paragraph("First heading.")
                {
                    Formatting = ParagraphFormatting.Default with { KeepWithNext = true }
                });
                doc.Blocks.Add(new Paragraph("Second heading.")
                {
                    Formatting = ParagraphFormatting.Default with { KeepWithNext = true }
                });
                doc.Blocks.Add(new Paragraph("Body paragraph with enough words to wrap over several lines "
                    + "and remain together with the headings.")
                {
                    Formatting = ParagraphFormatting.Default with { KeepLinesTogether = true }
                });

                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(600, 3000));
                var firstBottom = view.GetPlacedForBlock(first).Max(g => g.Y);
                var second = view.GetPlacedForBlock(first + 1);
                gaps.Add(second.Min(g => g.Y) - firstBottom);
                gaps.Add(view.GetPlacedForBlock(first + 2).Min(g => g.Y) - second.Max(g => g.Y));
            }
        });

        if (!ran) return;
        gaps.Should().OnlyContain(gap => gap < 60, "the heading chain must not split at a page boundary");
    }

    [Fact]
    public async Task KeepWithNext_reserves_the_first_table_row_after_a_heading_chain()
    {
        var keptGaps = new List<double>();
        var unkeptGaps = new List<double>();
        var ran = await OnUiThread(() =>
        {
            foreach (var keep in new[] { false, true })
            for (var fillers = 3; fillers <= 9; fillers++)
            {
                var doc = TextDocument.CreateEmpty();
                doc.Blocks.Clear();
                doc.Page.WidthPt = 360;
                doc.Page.HeightPt = 216;
                doc.Page.MarginLeftPt = doc.Page.MarginRightPt = 36;
                doc.Page.MarginTopPt = doc.Page.MarginBottomPt = 36;
                for (var i = 0; i < fillers; i++)
                    doc.Blocks.Add(new Paragraph($"Filler {i}."));

                doc.Blocks.Add(new Paragraph("First heading") { Formatting = ParagraphFormatting.Default with { KeepWithNext = keep } });
                var heading = doc.Blocks.Count;
                doc.Blocks.Add(new Paragraph("Second heading") { Formatting = ParagraphFormatting.Default with { KeepWithNext = keep } });
                var row = new TableRow { HeightPt = 55, HeightRule = TableRowHeightRule.Exact };
                row.Cells.Add(new TableCell("Table content"));
                var table = new Table();
                table.Rows.Add(row);
                doc.Blocks.Add(table);

                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(600, 3000));
                var headingY = view.GetPlacedForBlock(heading).Max(g => g.Y);
                var tableY = view.GetPlacedForBlock(heading + 1).Min(g => g.Y);
                (keep ? keptGaps : unkeptGaps).Add(tableY - headingY);
            }
        });

        if (!ran) return;
        keptGaps.Should().OnlyContain(gap => gap < 80);
        unkeptGaps.Should().Contain(gap => gap > 80);
    }

    // Sibling/no-regression: an otherwise-identical heading WITHOUT KeepWithNext set must still be
    // free to split from the paragraph that follows it at the same low-space page boundary -- the fix
    // must be gated strictly on the flag, not applied to every short paragraph ahead of a long one.
    [Fact]
    public async Task Without_KeepWithNext_the_same_low_space_boundary_still_lets_the_heading_split_from_the_next_paragraph()
    {
        double headingBottomY = double.NaN;
        double bodyTopY = double.NaN;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.WidthPt = 360;
            doc.Page.HeightPt = 216;
            doc.Page.MarginLeftPt = 36;
            doc.Page.MarginRightPt = 36;
            doc.Page.MarginTopPt = 36;
            doc.Page.MarginBottomPt = 36;

            for (var index = 0; index < 8; index++)
                doc.Blocks.Add(new Paragraph($"Filler paragraph {index + 1}."));

            var headingIndex = doc.Blocks.Count;
            doc.Blocks.Add(new Paragraph("A short heading."));
            var bodyIndex = doc.Blocks.Count;
            doc.Blocks.Add(new Paragraph(
                "A wrapped paragraph that has enough words to span several measured lines and must " +
                "move as one unit at a page boundary.")
            {
                // Stated explicitly rather than leaning on the widow-control default: Word's widow
                // control guards a stranded line, it does not hold a paragraph together, so an
                // omitted token lets this paragraph split and the pair would stop isolating
                // KeepWithNext. Keep-lines-together is the setting that actually means "one unit".
                Formatting = ParagraphFormatting.Default with { KeepLinesTogether = true }
            });

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(600, 3000));

            headingBottomY = view.GetPlacedForBlock(headingIndex).Select(glyph => glyph.Y).Max();
            bodyTopY = view.GetPlacedForBlock(bodyIndex).Select(glyph => glyph.Y).Min();
        });

        if (!ran) return;

        (bodyTopY - headingBottomY).Should().BeGreaterThan(60,
            "without KeepWithNext, the heading remains free to be the last content on a page while " +
            "the following paragraph starts on the next page");
    }

    // ── Test 4: All glyphs land in one of the two column bands ─────────────────────────────────────

    [Fact]
    public async Task TwoColumn_all_glyphs_fall_within_a_column_band()
    {
        (double Left, double Width) band0 = default;
        (double Left, double Width) band1 = default;
        bool allWithinBands = true;
        int testedGlyphs = 0;

        var ran = await OnUiThread(() =>
        {
            var doc = DocWith(new PageSettings
            {
                WidthPt = 612, HeightPt = 792,
                MarginLeftPt = 72, MarginRightPt = 72,
                MarginTopPt = 72, MarginBottomPt = 72,
                ColumnCount = 2,
                ColumnSpacingPt = 36,
            }, paragraphs: 30);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));

            band0 = view.LayoutColumnBand(0);
            band1 = view.LayoutColumnBand(1);
            const double tolerance = 3.0; // allow minor rounding at column edges

            for (var bi = 0; bi < view.BlockCount; bi++)
            {
                foreach (var g in view.GetPlacedForBlock(bi))
                {
                    testedGlyphs++;
                    var inBand0 = g.X >= band0.Left - tolerance
                                  && g.X < band0.Left + band0.Width + tolerance;
                    var inBand1 = g.X >= band1.Left - tolerance
                                  && g.X < band1.Left + band1.Width + tolerance;
                    if (!inBand0 && !inBand1)
                        allWithinBands = false;
                }
            }
        });

        if (!ran) return;
        testedGlyphs.Should().BeGreaterThan(0, "at least some glyphs must have been placed");
        allWithinBands.Should().BeTrue(
            "every glyph must fall within column band 0 or column band 1");
    }

    // ── Test 5: ColumnCount=1 — no column band shift (regression guard) ─────────────────────────────

    [Fact]
    public async Task SingleColumn_glyphs_stay_in_content_left_position()
    {
        (double Left, double Width) band0 = default;
        bool allInBand = true;
        int testedGlyphs = 0;

        var ran = await OnUiThread(() =>
        {
            var doc = DocWith(new PageSettings
            {
                WidthPt = 612, HeightPt = 792,
                MarginLeftPt = 72, MarginRightPt = 72,
                MarginTopPt = 72, MarginBottomPt = 72,
                ColumnCount = 1,
            }, paragraphs: 10);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));

            band0 = view.LayoutColumnBand(0);

            for (var bi = 0; bi < view.BlockCount; bi++)
            {
                foreach (var g in view.GetPlacedForBlock(bi))
                {
                    testedGlyphs++;
                    var inBand0 = g.X >= band0.Left - 3.0 && g.X < band0.Left + band0.Width + 3.0;
                    if (!inBand0) allInBand = false;
                }
            }
        });

        if (!ran) return;
        testedGlyphs.Should().BeGreaterThan(0);
        allInBand.Should().BeTrue(
            "single-column: all glyphs must remain in the one content column");
    }

    // ── Test 6: ColumnsLineBetween flag preserved in introspection ──────────────────────────────────

    [Fact]
    public async Task ColumnsLineBetween_flag_is_reflected_in_layout_state()
    {
        int colCount = -1;
        bool lineBetween = false;

        var ran = await OnUiThread(() =>
        {
            var doc = DocWith(new PageSettings
            {
                ColumnCount = 2,
                ColumnSpacingPt = 36,
                ColumnsLineBetween = true,
            }, paragraphs: 5);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            colCount    = view.LayoutColumnCount;
            lineBetween = view.Document.Page.ColumnsLineBetween;
        });

        if (!ran) return;
        colCount.Should().Be(2);
        lineBetween.Should().BeTrue("model flag must round-trip through LoadDocument");
    }

    // ── Test 7: WebLayout always uses single column regardless of ColumnCount ──────────────────────

    [Fact]
    public async Task WebLayout_always_uses_single_column()
    {
        int colCount = -1;

        var ran = await OnUiThread(() =>
        {
            var doc = DocWith(new PageSettings { ColumnCount = 2, ColumnSpacingPt = 36 }, 5);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.ViewMode = DocumentViewMode.WebLayout;
            view.Measure(new Size(816, 4000));
            colCount = view.LayoutColumnCount;
        });

        if (!ran) return;
        colCount.Should().Be(1, "WebLayout ignores ColumnCount and always uses a single column");
    }

    // ── Test 8: Draft mode always uses single column regardless of ColumnCount ──────────────────────

    [Fact]
    public async Task DraftMode_always_uses_single_column()
    {
        int colCount = -1;

        var ran = await OnUiThread(() =>
        {
            var doc = DocWith(new PageSettings { ColumnCount = 3, ColumnSpacingPt = 18 }, 5);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.ViewMode = DocumentViewMode.Draft;
            view.Measure(new Size(816, 4000));
            colCount = view.LayoutColumnCount;
        });

        if (!ran) return;
        colCount.Should().Be(1, "Draft mode ignores ColumnCount and always uses a single column");
    }

    // ── freew-columns-flow F2: unequal-width column preset must fill the content width ──────────────

    /// <summary>
    /// Regression test for freew-columns-flow F2. FreeW's own 'Left' column preset declares two
    /// unequal-width columns (108pt narrow / 324pt wide, 36pt gap). BuildColumnPlan approximates this
    /// with a single WidthDip (the narrowest column, 108pt = 144 DIP) since the shared plan type has no
    /// per-column width array. Before the fix, DocumentView placed both columns back-to-back at that
    /// narrow width (144+48+144 = 336 DIP of the 624 DIP content width), leaving ~288 DIP (46%) of the
    /// page unexplained blank space and wrapping the 'wide' column as if it were only 108pt. After the
    /// fix, the fixed column COUNT (2) is preserved but the width is redistributed to fill the full
    /// content width, matching the no-explicit-widths equal-column formula.
    /// </summary>
    [Fact]
    public async Task TwoColumn_unequal_preset_uses_authored_proportions()
    {
        int colCount = -1;
        double colWidth = -1, colGap = -1, contentWidthUsed = -1;
        (double Left, double Width) band0 = default;
        (double Left, double Width) band1 = default;

        var ran = await OnUiThread(() =>
        {
            // 8.5"x11" page, 1" margins => content width = 6.5in = 468pt = 624 DIP.
            // 'Left' preset: narrow column 108pt, wide column 324pt, gap 36pt (=48 DIP).
            var doc = DocWith(new PageSettings
            {
                WidthPt = 612, HeightPt = 792,
                MarginLeftPt = 72, MarginRightPt = 72,
                MarginTopPt = 72, MarginBottomPt = 72,
                ColumnCount = 2,
                ColumnSpacingPt = 36,
                ColumnWidthsPt = new List<double> { 108, 324 },
            }, 5);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            colCount = view.LayoutColumnCount;
            colWidth = view.LayoutColumnWidth;
            colGap   = view.LayoutColumnGap;
            band0    = view.LayoutColumnBand(0);
            band1    = view.LayoutColumnBand(1);
            contentWidthUsed = (band1.Left + band1.Width) - band0.Left;
        });

        if (!ran) return;

        colCount.Should().Be(2, "the preset still declares two columns");
        colGap.Should().BeApproximately(48, 0.01, "36pt gap converts to 48 DIP");
        colWidth.Should().BeApproximately(288, 0.01);
        band0.Width.Should().BeApproximately(144, 0.01);
        band1.Width.Should().BeApproximately(432, 0.01);
        band1.Left.Should().BeApproximately(band0.Left + band0.Width + colGap, 0.01);
        contentWidthUsed.Should().BeApproximately(624, 0.5,
            "both columns plus the gap between them must span the full content width");
    }

    [Fact]
    public async Task Unequal_columns_wrap_text_to_each_actual_width()
    {
        int narrowLines = 0, wideLines = 0;
        var ran = await OnUiThread(() =>
        {
            var doc = DocWith(new PageSettings
            {
                ColumnCount = 2, ColumnSpacingPt = 24, ColumnWidthsPt = [108, 336]
            }, 0);
            var paragraph = new Paragraph(string.Concat(Enumerable.Repeat("word ", 24)));
            paragraph.Runs.Add(Run.ColumnBreak());
            paragraph.Runs.Add(new Run(string.Concat(Enumerable.Repeat("word ", 24))));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var first = view.LayoutColumnBand(0);
            var second = view.LayoutColumnBand(1);
            var glyphs = view.GetPlacedForBlock(0).ToArray();
            narrowLines = glyphs.Where(g => g.X >= first.Left - 1 && g.X < first.Left + first.Width)
                .Select(g => Math.Round(g.Y)).Distinct().Count();
            wideLines = glyphs.Where(g => g.X >= second.Left - 1 && g.X < second.Left + second.Width)
                .Select(g => Math.Round(g.Y)).Distinct().Count();
        });
        if (!ran) return;
        wideLines.Should().BeGreaterThan(0);
        narrowLines.Should().BeGreaterThan(wideLines);
    }

    [Fact]
    public async Task Continuous_sections_with_equal_counts_use_their_own_widths_and_rules()
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWith(new PageSettings
            {
                ColumnCount = 2, ColumnSpacingPt = 24, ColumnWidthsPt = [324, 120],
                ColumnsLineBetween = true
            }, 0);
            doc.Blocks.Add(new Paragraph("FirstSection")
            {
                SectionBreak = new Section(new PageSettings
                {
                    ColumnCount = 2, ColumnSpacingPt = 24, ColumnWidthsPt = [120, 324],
                    ColumnsLineBetween = true
                }, SectionBreakKind.Continuous)
            });
            doc.Blocks.Add(new Paragraph("SecondSection"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            var pages = view.BuildPdfContent().Pages;
            pages.Should().HaveCount(1);
            var rules = pages[0].Ops.OfType<Free.Shared.Pdf.PdfLine>().ToArray();
            rules.Should().HaveCount(2);
            rules[0].X1.Should().NotBeApproximately(rules[1].X1, 1);
            var firstY = view.GetPlacedForBlock(0).Min(glyph => glyph.Y);
            var secondY = view.GetPlacedForBlock(1).Min(glyph => glyph.Y);
            (secondY - firstY).Should().BeGreaterThan(10);
        });
        if (!ran) return;
    }

    /// <summary>
    /// Sibling no-regression guard: when no explicit unequal widths are declared, BuildColumnPlan
    /// already computes the fill-to-content-width quotient directly, so the F2 fix's redistribution
    /// must be a no-op here (same result, not a second, different stretch).
    /// </summary>
    [Fact]
    public async Task TwoColumn_equal_width_geometry_is_unaffected_by_the_stretch_fix()
    {
        double colWidth = -1;

        var ran = await OnUiThread(() =>
        {
            var doc = DocWith(new PageSettings
            {
                WidthPt = 612, HeightPt = 792,
                MarginLeftPt = 72, MarginRightPt = 72,
                MarginTopPt = 72, MarginBottomPt = 72,
                ColumnCount = 2,
                ColumnSpacingPt = 36,
            }, 5);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            colWidth = view.LayoutColumnWidth;
        });

        if (!ran) return;

        // Same value asserted by TwoColumn_layout_computes_correct_column_geometry: (468-36)/2 = 216pt = 288 DIP.
        colWidth.Should().BeApproximately(288, 0.01);
    }
}
