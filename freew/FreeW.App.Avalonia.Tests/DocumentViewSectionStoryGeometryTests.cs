using System.Linq;
using System;
using System.Threading.Tasks;
using Avalonia;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewSectionStoryGeometryTests
{
    [Fact]
    public async Task Multiple_continuous_sections_balance_each_segment_in_order()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            // Isolate continuous-section geometry from application-default line pitch.
            doc.UseWordApplicationDefaultLineSpacing = false;
            doc.Blocks.Clear();
            doc.Page.ColumnCount = 1;
            doc.Page.ColumnsLineBetween = true;
            for (var section = 0; section < 3; section++)
            {
                for (var index = 0; index < 12; index++)
                {
                    var paragraph = new Paragraph($"S{section}Line{index:000}");
                    if (index == 11 && section < 2)
                        paragraph.SectionBreak = new Section(new PageSettings
                        {
                            WidthPt = doc.Page.WidthPt, HeightPt = doc.Page.HeightPt,
                            ColumnCount = section == 0 ? 1 : 2, ColumnsLineBetween = true
                        }, SectionBreakKind.Continuous);
                    doc.Blocks.Add(paragraph);
                }
            }
            var view = new DocumentView();
            view.LoadDocument(doc);
            var pages = view.BuildPdfContent().Pages;
            pages.Should().HaveCount(view.PageCount);
            var text = pages.SelectMany((page, index) => page.Ops.FlattenClips().OfType<PdfText>()
                .Select(item => (Text: item, Position: index * 1_000_000d - item.Y))).ToArray();
            var first = text.Where(item => item.Text.Text.StartsWith("S0Line", StringComparison.Ordinal)).ToArray();
            var middle = text.Where(item => item.Text.Text.StartsWith("S1Line", StringComparison.Ordinal)).ToArray();
            var last = text.Where(item => item.Text.Text.StartsWith("S2Line", StringComparison.Ordinal)).ToArray();
            first.Should().HaveCount(12);
            middle.Should().HaveCount(12);
            last.Should().HaveCount(12);
            middle.Select(item => Math.Round(item.Text.X)).Distinct().Should().HaveCount(2);
            middle.Min(item => item.Position).Should().BeGreaterThan(first.Max(item => item.Position));
            last.Min(item => item.Position).Should().BeGreaterThan(middle.Max(item => item.Position));
            pages.SelectMany(page => page.Ops.FlattenClips()).OfType<PdfLine>().Should().HaveCount(1);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Continuous_sections_on_a_facing_page_use_their_own_mirrored_margins()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.MirrorMargins = true;
            doc.Page.MarginLeftPt = 80;
            doc.Page.MarginRightPt = 60;
            doc.Page.ColumnCount = 2;
            var firstPage = new PageSettings
            {
                MarginLeftPt = 110,
                MarginRightPt = 45,
                GutterPt = 10
            };
            doc.Blocks.Add(new Paragraph("First"));
            doc.Blocks.Add(new Paragraph("Before")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true },
                SectionBreak = new Section(firstPage, SectionBreakKind.Continuous)
            });
            doc.Blocks.Add(new Paragraph("After"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(1000, 5000));
            var pages = view.BuildPdfContent().Pages;
            pages.Should().HaveCount(2);
            var facing = pages[1].Ops.FlattenClips().OfType<PdfText>().ToArray();
            facing.Single(t => t.Text == "Before").X.Should().BeApproximately(45, 0.1);
            facing.Single(t => t.Text == "After").X.Should().BeApproximately(60, 0.1);
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public async Task Continuous_column_changes_share_a_page_without_overlapping(int firstColumns, int finalColumns)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.ColumnCount = finalColumns;
            doc.Page.ColumnSpacingPt = 24;
            doc.Page.ColumnsLineBetween = true;
            for (var index = 0; index < 12; index++)
            {
                var paragraph = new Paragraph($"First{index:000}");
                if (index == 11)
                    paragraph.SectionBreak = new Section(new PageSettings
                    {
                        WidthPt = doc.Page.WidthPt, HeightPt = doc.Page.HeightPt,
                        ColumnCount = firstColumns, ColumnSpacingPt = 24, ColumnsLineBetween = true
                    }, SectionBreakKind.Continuous);
                doc.Blocks.Add(paragraph);
            }
            for (var index = 0; index < 65; index++)
                doc.Blocks.Add(new Paragraph($"Final{index:000}"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            var pages = view.BuildPdfContent().Pages;
            var firstPage = pages[0].Ops.FlattenClips().OfType<PdfText>().ToArray();
            var first = firstPage.Where(text => text.Text.StartsWith("First", StringComparison.Ordinal)).ToArray();
            var final = firstPage.Where(text => text.Text.StartsWith("Final", StringComparison.Ordinal)).ToArray();
            first.Should().HaveCount(12);
            final.Should().NotBeEmpty();
            first.Select(text => Math.Round(text.X)).Distinct().Should().HaveCount(firstColumns);
            final.Max(text => text.Y).Should().BeLessThan(first.Min(text => text.Y));
            pages.SelectMany(page => page.Ops.FlattenClips().OfType<PdfText>())
                .Count(text => text.Text.StartsWith("Final", StringComparison.Ordinal)).Should().Be(65);
            pages[0].Ops.FlattenClips().OfType<PdfLine>().Should().HaveCount(1);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Section_columns_preserve_footnote_continuations()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.WidthPt = 792;
            doc.Page.HeightPt = 612;
            doc.Page.ColumnCount = 1;
            var first = new Paragraph("FirstBody ");
            first.Runs.Add(Run.FootnoteReference(1));
            doc.Blocks.Add(first);
            for (var index = 0; index < 45; index++)
            {
                var paragraph = new Paragraph($"FirstLine{index:000}");
                if (index == 44)
                    paragraph.SectionBreak = new Section(new PageSettings
                    {
                        WidthPt = 612, HeightPt = 792, ColumnCount = 2,
                        ColumnSpacingPt = 24, ColumnsLineBetween = true
                    }, SectionBreakKind.NextPage);
                doc.Blocks.Add(paragraph);
            }
            doc.Blocks.Add(new Paragraph("FinalBody"));
            doc.Footnotes[1] = new Footnote(1,
                string.Join(" ", Enumerable.Range(0, 800).Select(index => $"fn{index:0000}")));
            var view = new DocumentView();
            view.LoadDocument(doc);
            var pages = view.BuildPdfContent().Pages;
            var firstPages = pages.Where(page => page.WidthPoints == 612).ToArray();
            firstPages.Length.Should().BeGreaterThan(1);
            pages.Last().WidthPoints.Should().Be(792);
            var words = firstPages.SelectMany(page => page.Ops.FlattenClips().OfType<PdfText>())
                .SelectMany(item => item.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Where(text => text.StartsWith("fn", StringComparison.Ordinal)).ToArray();
            words.Should().HaveCount(800);
            words.Distinct().Should().HaveCount(800);
            pages.Last().Ops.FlattenClips().OfType<PdfText>().Select(item => item.Text).Should().Contain("FinalBody");
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(2, 1, 612, 792, 612, 792)]
    [InlineData(1, 3, 612, 792, 792, 612)]
    [InlineData(3, 2, 792, 612, 612, 792)]
    public async Task Page_breaking_sections_use_their_own_column_counts_and_rules(
        int firstColumns, int finalColumns, int firstWidth, int firstHeight, int finalWidth, int finalHeight)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.WidthPt = finalWidth;
            doc.Page.HeightPt = finalHeight;
            doc.Page.ColumnCount = finalColumns;
            doc.Page.ColumnSpacingPt = 30;
            doc.Page.ColumnsLineBetween = true;
            for (var index = 0; index < 85; index++)
            {
                var paragraph = new Paragraph($"First{index:000}");
                if (index == 84)
                    paragraph.SectionBreak = new Section(new PageSettings
                    {
                        WidthPt = firstWidth, HeightPt = firstHeight, ColumnCount = firstColumns,
                        ColumnSpacingPt = 24, ColumnsLineBetween = true
                    }, SectionBreakKind.NextPage);
                doc.Blocks.Add(paragraph);
            }
            for (var index = 0; index < 85; index++)
                doc.Blocks.Add(new Paragraph($"Final{index:000}"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            var pages = view.BuildPdfContent().Pages;
            foreach (var (prefix, count, width, height) in new[]
                { ("First", firstColumns, firstWidth, firstHeight), ("Final", finalColumns, finalWidth, finalHeight) })
            {
                var sectionPages = pages.Where(page => page.Ops.FlattenClips().OfType<PdfText>()
                    .Any(text => text.Text.StartsWith(prefix, StringComparison.Ordinal))).ToArray();
                sectionPages.Should().NotBeEmpty();
                sectionPages.Should().OnlyContain(page => page.WidthPoints == width && page.HeightPoints == height);
                var text = sectionPages.SelectMany(page => page.Ops.FlattenClips().OfType<PdfText>())
                    .Where(item => item.Text.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
                text.Should().HaveCount(85);
                text.Select(item => Math.Round(item.X)).Distinct().Should().HaveCount(count);
                foreach (var page in sectionPages)
                    page.Ops.FlattenClips().OfType<PdfLine>().Should().HaveCount(count - 1);
            }
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(612, 792, 792, 612)]
    [InlineData(792, 612, 612, 792)]
    public async Task Section_page_fields_include_owned_footnote_continuations(
        int firstWidth, int firstHeight, int finalWidth, int finalHeight)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.WidthPt = finalWidth;
            doc.Page.HeightPt = finalHeight;
            var firstField = Run.ComplexFieldRun(" SECTIONPAGES ", "stale");
            doc.Blocks.Add(new Paragraph { Runs = { firstField } });
            var reference = new Paragraph("Reference ");
            reference.Runs.Add(Run.FootnoteReference(1));
            reference.SectionBreak = new Section(new PageSettings { WidthPt = firstWidth, HeightPt = firstHeight },
                SectionBreakKind.NextPage);
            doc.Blocks.Add(reference);
            var finalField = Run.ComplexFieldRun(" SECTIONPAGES ", "stale");
            doc.Blocks.Add(new Paragraph { Runs = { finalField } });
            for (var index = 0; index < 70; index++)
                doc.Blocks.Add(new Paragraph($"FinalLine{index:000}"));
            doc.Footnotes[1] = new Footnote(1,
                string.Join(" ", Enumerable.Range(0, 800).Select(index => $"fn{index:0000}")));
            var view = new DocumentView();
            view.LoadDocument(doc);
            var pages = view.BuildPdfContent().Pages;
            var firstCount = pages.Count(page => page.WidthPoints == firstWidth);
            var finalCount = pages.Count(page => page.WidthPoints == finalWidth);
            firstCount.Should().BeGreaterThan(1);
            finalCount.Should().BeGreaterThan(1);
            string.Concat(view.GetPlacedForBlock(0).Select(item => item.Ch)).Should().Be(firstCount.ToString());
            string.Concat(view.GetPlacedForBlock(2).Select(item => item.Ch)).Should().Be(finalCount.ToString());
            firstField.Text.Should().Be("stale");
            finalField.Text.Should().Be("stale");
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(612, 792, 792, 612)]
    [InlineData(792, 612, 612, 792)]
    public async Task Long_footnotes_do_not_cross_into_a_different_section_paper(
        int firstWidth, int firstHeight, int finalWidth, int finalHeight)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.WidthPt = finalWidth;
            doc.Page.HeightPt = finalHeight;
            doc.Page.MarginLeftPt = 90;
            var first = new Paragraph("FirstBody ");
            first.Runs.Add(Run.FootnoteReference(1));
            doc.Blocks.Add(first);
            for (var index = 0; index < 35; index++)
                doc.Blocks.Add(new Paragraph($"FirstLine{index:000}"));
            doc.Blocks.Add(new Paragraph("Section boundary")
            {
                SectionBreak = new Section(new PageSettings
                {
                    WidthPt = firstWidth, HeightPt = firstHeight, MarginLeftPt = 120
                }, SectionBreakKind.NextPage)
            });
            var final = new Paragraph("FinalBody ");
            final.Runs.Add(Run.FootnoteReference(2));
            doc.Blocks.Add(final);
            doc.Footnotes[1] = new Footnote(1,
                string.Join(" ", Enumerable.Range(0, 800).Select(index => $"fn{index:0000}")));
            doc.Footnotes[2] = new Footnote(2, "FinalFootnote");
            var view = new DocumentView();
            view.LoadDocument(doc);
            var pages = view.BuildPdfContent().Pages;
            var firstPages = pages.Where(page => page.WidthPoints == firstWidth).ToArray();
            var finalPages = pages.Where(page => page.WidthPoints == finalWidth).ToArray();
            firstPages.Length.Should().BeGreaterThan(1);
            finalPages.Length.Should().BeGreaterThan(0);
            firstPages.Should().OnlyContain(page => page.HeightPoints == firstHeight);
            finalPages.Should().OnlyContain(page => page.HeightPoints == finalHeight);
            var firstWords = firstPages.SelectMany(page => page.Ops.FlattenClips().OfType<PdfText>())
                .SelectMany(item => item.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Where(text => text.StartsWith("fn", StringComparison.Ordinal)).ToArray();
            firstWords.Should().HaveCount(800);
            firstWords.Distinct().Should().HaveCount(800);
            finalPages.SelectMany(page => page.Ops.FlattenClips().OfType<PdfText>())
                .Select(item => item.Text).Should().Contain("FinalFootnote");
            finalPages.SelectMany(page => page.Ops.FlattenClips().OfType<PdfText>())
                .Select(item => item.Text).Should().NotContain(text => text.StartsWith("fn", StringComparison.Ordinal));
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(612, 792, 792, 612)]
    [InlineData(792, 612, 612, 792)]
    public async Task Long_final_section_footnotes_keep_continuation_pages_on_final_paper(
        int firstWidth, int firstHeight, int finalWidth, int finalHeight)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.WidthPt = finalWidth;
            doc.Page.HeightPt = finalHeight;
            doc.FinalSectionHeadersFooters.Footer = new HeaderFooter("Final footer");
            doc.Blocks.Add(new Paragraph("First section")
            {
                SectionBreak = new Section(new PageSettings { WidthPt = firstWidth, HeightPt = firstHeight },
                    SectionBreakKind.NextPage)
            });
            var body = new Paragraph("Final section ");
            body.Runs.Add(Run.FootnoteReference(1));
            doc.Blocks.Add(body);
            for (var index = 0; index < 85; index++)
                doc.Blocks.Add(new Paragraph($"Body{index:000}"));
            doc.Footnotes[1] = new Footnote(1,
                string.Join(" ", Enumerable.Range(0, 800).Select(index => $"fn{index:0000}")));
            var view = new DocumentView();
            view.LoadDocument(doc);
            var pages = view.BuildPdfContent().Pages;
            pages.Count.Should().BeGreaterThan(3);
            pages[0].WidthPoints.Should().Be(firstWidth);
            pages[0].HeightPoints.Should().Be(firstHeight);
            foreach (var page in pages.Skip(1))
            {
                page.WidthPoints.Should().Be(finalWidth);
                page.HeightPoints.Should().Be(finalHeight);
                page.Ops.FlattenClips().OfType<PdfText>().Select(item => item.Text).Should().Contain("Final footer");
            }
            var words = pages.SelectMany(page => page.Ops.FlattenClips().OfType<PdfText>())
                .SelectMany(item => item.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Where(text => text.StartsWith("fn", StringComparison.Ordinal)).ToArray();
            words.Should().HaveCount(800);
            words.Distinct().Should().HaveCount(800);
            pages.Count(page => page.Ops.FlattenClips().OfType<PdfText>()
                .Any(item => item.Text.StartsWith("fn", StringComparison.Ordinal))).Should().BeGreaterThan(1);
            pages.SelectMany(page => page.Ops.FlattenClips().OfType<PdfText>())
                .Count(item => item.Text.StartsWith("Body", StringComparison.Ordinal)).Should().Be(85);
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(612, 792, 792, 612)]
    [InlineData(792, 612, 612, 792)]
    public async Task Mixed_paper_sizes_place_short_footnotes_in_their_own_section(
        int firstWidth, int firstHeight, int finalWidth, int finalHeight)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.WidthPt = finalWidth;
            doc.Page.HeightPt = finalHeight;
            doc.Page.MarginLeftPt = 90;
            doc.Page.MarginBottomPt = 90;
            var first = new Paragraph("First section ");
            first.Runs.Add(Run.FootnoteReference(1));
            first.SectionBreak = new Section(new PageSettings
            {
                WidthPt = firstWidth, HeightPt = firstHeight, MarginLeftPt = 120, MarginBottomPt = 110
            }, SectionBreakKind.NextPage);
            doc.Blocks.Add(first);
            var final = new Paragraph("Final section ");
            final.Runs.Add(Run.FootnoteReference(2));
            doc.Blocks.Add(final);
            doc.Footnotes[1] = new Footnote(1, "FirstFootnote");
            doc.Footnotes[2] = new Footnote(2, "FinalFootnote");
            var view = new DocumentView();
            view.LoadDocument(doc);
            var pages = view.BuildPdfContent().Pages;
            pages.Should().HaveCount(2);
            pages[0].WidthPoints.Should().Be(firstWidth);
            pages[0].HeightPoints.Should().Be(firstHeight);
            pages[1].WidthPoints.Should().Be(finalWidth);
            pages[1].HeightPoints.Should().Be(finalHeight);
            var firstNote = pages[0].Ops.FlattenClips().OfType<PdfText>().Single(item => item.Text == "FirstFootnote");
            var finalNote = pages[1].Ops.FlattenClips().OfType<PdfText>().Single(item => item.Text == "FinalFootnote");
            firstNote.X.Should().BeInRange(120, 150);
            finalNote.X.Should().BeInRange(90, 120);
            firstNote.Y.Should().BeInRange(110, 150);
            finalNote.Y.Should().BeInRange(90, 130);
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(612, 792, 792, 612)]
    [InlineData(792, 612, 612, 792)]
    public async Task Mixed_paper_sizes_keep_endnotes_on_final_section_paper(
        int firstWidth, int firstHeight, int finalWidth, int finalHeight)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.WidthPt = finalWidth;
            doc.Page.HeightPt = finalHeight;
            doc.Page.MarginLeftPt = 100;
            doc.Page.MarginRightPt = 80;
            doc.FinalSectionHeadersFooters.Footer = new HeaderFooter("Final footer");
            doc.Blocks.Add(new Paragraph("First section")
            {
                SectionBreak = new Section(new PageSettings { WidthPt = firstWidth, HeightPt = firstHeight },
                    SectionBreakKind.NextPage)
            });
            var body = new Paragraph("Final section ");
            body.Runs.Add(Run.EndnoteReference(1));
            doc.Blocks.Add(body);
            var note = new Endnote(1);
            for (var index = 0; index < 100; index++)
                note.Content.Add(new Paragraph($"Endnote{index:000}"));
            doc.Endnotes[1] = note;

            var view = new DocumentView();
            view.LoadDocument(doc);
            var pages = view.BuildPdfContent().Pages;
            pages.Count.Should().BeGreaterThan(2);
            pages[0].WidthPoints.Should().Be(firstWidth);
            pages[0].HeightPoints.Should().Be(firstHeight);
            foreach (var page in pages.Skip(1))
            {
                page.WidthPoints.Should().Be(finalWidth);
                page.HeightPoints.Should().Be(finalHeight);
                var text = page.Ops.FlattenClips().OfType<PdfText>().ToArray();
                text.Should().Contain(item => item.Text == "Final footer");
                text.Where(item => item.Text.StartsWith("Endnote", StringComparison.Ordinal))
                    .Should().OnlyContain(item => item.X >= 99 && item.X < finalWidth - 80
                        && item.Y >= 72 && item.Y <= finalHeight - 72);
            }
            pages.SelectMany(page => page.Ops.FlattenClips().OfType<PdfText>())
                .Count(item => item.Text.StartsWith("Endnote", StringComparison.Ordinal)).Should().Be(100);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Mixed_paper_sizes_reflow_each_section_across_its_own_pages()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.WidthPt = 612;
            doc.Page.HeightPt = 792;
            var landscape = new PageSettings { WidthPt = 792, HeightPt = 612 };
            for (var index = 0; index < 70; index++)
            {
                var paragraph = new Paragraph($"A{index:00}");
                if (index == 69)
                    paragraph.SectionBreak = new Section(landscape, SectionBreakKind.NextPage);
                doc.Blocks.Add(paragraph);
            }
            for (var index = 0; index < 70; index++)
                doc.Blocks.Add(new Paragraph($"B{index:00}"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            var pages = view.BuildPdfContent().Pages;
            pages.Should().HaveCountGreaterThan(3);
            var all = pages.SelectMany(page => page.Ops.FlattenClips().OfType<PdfText>()).ToArray();
            all.Where(text => text.Text.StartsWith("A", StringComparison.Ordinal)).Should().HaveCount(70);
            all.Where(text => text.Text.StartsWith("B", StringComparison.Ordinal)).Should().HaveCount(70);
            foreach (var page in pages)
            {
                var text = page.Ops.FlattenClips().OfType<PdfText>().ToArray();
                var isLandscape = text.Any(item => item.Text.StartsWith("A", StringComparison.Ordinal));
                page.WidthPoints.Should().Be(isLandscape ? 792 : 612);
                page.HeightPoints.Should().Be(isLandscape ? 612 : 792);
                text.Should().OnlyContain(item => item.Y >= 72 && item.Y <= page.HeightPoints - 72);
            }
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(612, 792, 792, 612, SectionBreakKind.NextPage)]
    [InlineData(792, 612, 612, 792, SectionBreakKind.NextPage)]
    [InlineData(612, 792, 792, 612, SectionBreakKind.Continuous)]
    public async Task Mixed_paper_sizes_paginate_and_export_in_section_coordinates(
        int firstWidth, int firstHeight, int finalWidth, int finalHeight, SectionBreakKind breakKind)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.WidthPt = finalWidth;
            doc.Page.HeightPt = finalHeight;
            doc.Page.PageBorder = new PageBorder("#0000FF", 1) { SpacePt = 12 };
            doc.FinalSectionHeadersFooters.Footer = new HeaderFooter("Final footer");
            var first = new PageSettings
            {
                WidthPt = firstWidth,
                HeightPt = firstHeight,
                PageBorder = new PageBorder("#FF0000", 1) { SpacePt = 12 }
            };
            doc.Blocks.Add(new Paragraph("First page")
            {
                SectionBreak = new Section(first, breakKind)
                {
                    HeadersFooters = new SectionHeadersFooters { Footer = new HeaderFooter("First footer") }
                }
            });
            doc.Blocks.Add(new Paragraph("Final page"));
            doc.Blocks.Add(new Paragraph("Final next")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            });
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(1200, 5000));
            var pages = view.BuildPdfContent().Pages;
            pages.Should().HaveCount(3);
            pages[0].WidthPoints.Should().Be(firstWidth);
            pages[0].HeightPoints.Should().Be(firstHeight);
            pages[1].WidthPoints.Should().Be(finalWidth);
            pages[1].HeightPoints.Should().Be(finalHeight);
            pages[2].WidthPoints.Should().Be(finalWidth);
            pages[2].HeightPoints.Should().Be(finalHeight);
            var firstText = pages[0].Ops.FlattenClips().OfType<PdfText>().ToArray();
            var finalText = pages[1].Ops.FlattenClips().OfType<PdfText>().ToArray();
            finalText.Select(text => text.Text).Should().Contain("Final page");
            firstText.Single(text => text.Text == "First page").Y.Should().BeGreaterThan(firstHeight - 110);
            finalText.Single(text => text.Text == "Final page").Y.Should().BeGreaterThan(finalHeight - 110);
            firstText.Single(text => text.Text == "First footer").Y.Should().BeLessThan(72);
            finalText.Single(text => text.Text == "Final footer").Y.Should().BeLessThan(72);
            pages[0].Ops.FlattenClips().OfType<PdfStrokeRect>().Single().Color.Should().Be(new PdfColor(255, 0, 0));
            var border = pages[1].Ops.FlattenClips().OfType<PdfStrokeRect>().Single();
            border.Color.Should().Be(new PdfColor(0, 0, 255));
            (border.Y + border.Height).Should().BeLessThan(finalHeight);
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(PageBorderDisplay.FirstPage, true, false)]
    [InlineData(PageBorderDisplay.NotFirstPage, false, true)]
    public async Task Page_borders_use_section_settings_and_section_relative_visibility(
        PageBorderDisplay display, bool secondPageBorder, bool thirdPageBorder)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.PageBorder = new PageBorder("#0000FF", 2)
            {
                Display = display,
                ZOrder = PageBorderZOrder.Behind
            };
            var firstPage = new PageSettings
            {
                PageBorder = new PageBorder("#FF0000", 1) { Display = PageBorderDisplay.FirstPage }
            };
            doc.Blocks.Add(new Paragraph("First")
            {
                SectionBreak = new Section(firstPage, SectionBreakKind.NextPage)
            });
            doc.Blocks.Add(new Paragraph("Second"));
            doc.Blocks.Add(new Paragraph("Third")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            });
            var view = new DocumentView();
            view.LoadDocument(doc);
            var pages = view.BuildPdfContent().Pages;
            pages.Should().HaveCount(3);
            var borders = pages.Select(page => page.Ops.FlattenClips().OfType<PdfStrokeRect>().ToArray()).ToArray();
            borders[0].Should().ContainSingle().Which.Color.Should().Be(new PdfColor(255, 0, 0));
            borders[1].Should().HaveCount(secondPageBorder ? 1 : 0);
            borders[2].Should().HaveCount(thirdPageBorder ? 1 : 0);
            foreach (var border in borders.Skip(1).SelectMany(items => items))
                border.Color.Should().Be(new PdfColor(0, 0, 255));
            var bluePage = secondPageBorder ? 1 : 2;
            pages[bluePage].Ops[0].Should().BeOfType<PdfStrokeRect>();
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(PageVerticalAlignment.Center, PageVerticalAlignment.Bottom)]
    [InlineData(PageVerticalAlignment.Bottom, PageVerticalAlignment.Top)]
    [InlineData(PageVerticalAlignment.Justified, PageVerticalAlignment.Center)]
    [InlineData(PageVerticalAlignment.Top, PageVerticalAlignment.Justified)]
    public async Task Body_alignment_uses_the_owning_section(
        PageVerticalAlignment firstAlignment, PageVerticalAlignment finalAlignment)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            double[] Positions(PageVerticalAlignment first, PageVerticalAlignment final)
            {
                var doc = TextDocument.CreateEmpty();
                doc.Blocks.Clear();
                doc.Page.VerticalAlignment = final;
                var firstPage = new PageSettings { VerticalAlignment = first };
                doc.Blocks.Add(new Paragraph("FirstA"));
                doc.Blocks.Add(new Paragraph("FirstB")
                {
                    SectionBreak = new Section(firstPage, SectionBreakKind.NextPage)
                });
                doc.Blocks.Add(new Paragraph("FinalA"));
                doc.Blocks.Add(new Paragraph("FinalB"));
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(816, 4000));
                var pages = view.BuildPdfContent().Pages;
                pages.Should().HaveCount(2);
                return pages.SelectMany(page => page.Ops.FlattenClips().OfType<PdfText>())
                    .OrderBy(item => item.Text, StringComparer.Ordinal).Select(item => item.Y).ToArray();
            }

            var top = Positions(PageVerticalAlignment.Top, PageVerticalAlignment.Top);
            var actual = Positions(firstAlignment, finalAlignment);
            actual.Should().HaveCount(4);
            void Check(int start, PageVerticalAlignment alignment)
            {
                var firstShift = top[start] - actual[start];
                var secondShift = top[start + 1] - actual[start + 1];
                // Both sections in this fixture occupy one page, so Word does not justify them.
                if (alignment is PageVerticalAlignment.Top or PageVerticalAlignment.Justified)
                {
                    firstShift.Should().BeApproximately(0, 0.1);
                    secondShift.Should().BeApproximately(0, 0.1);
                }
                else
                {
                    firstShift.Should().BeGreaterThan(100);
                    secondShift.Should().BeApproximately(firstShift, 0.1);
                }
            }
            Check(0, finalAlignment);
            Check(2, firstAlignment);
            var center = firstAlignment == PageVerticalAlignment.Center || finalAlignment == PageVerticalAlignment.Center;
            var bottom = firstAlignment == PageVerticalAlignment.Bottom || finalAlignment == PageVerticalAlignment.Bottom;
            if (center && bottom)
            {
                var firstShift = top[0] - actual[0];
                var secondShift = top[2] - actual[2];
                (finalAlignment == PageVerticalAlignment.Bottom ? firstShift : secondShift)
                    .Should().BeApproximately(2 * (finalAlignment == PageVerticalAlignment.Center ? firstShift : secondShift), 0.1);
            }
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(180, 160, 36, 48)]
    [InlineData(36, 48, 180, 160)]
    public async Task Body_paginates_with_each_sections_vertical_margins(
        int firstTop, int firstBottom, int finalTop, int finalBottom)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.MarginTopPt = finalTop;
            doc.Page.MarginBottomPt = finalBottom;
            var firstPage = new PageSettings { MarginTopPt = firstTop, MarginBottomPt = firstBottom };
            for (var index = 0; index < 45; index++)
            {
                var paragraph = new Paragraph($"A{index:00}");
                if (index == 44)
                    paragraph.SectionBreak = new Section(firstPage, SectionBreakKind.NextPage);
                doc.Blocks.Add(paragraph);
            }
            for (var index = 0; index < 45; index++)
                doc.Blocks.Add(new Paragraph($"B{index:00}"));

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 5000));
            var pages = view.BuildPdfContent().Pages;
            pages.Count.Should().BeGreaterThan(2);
            var text = pages.SelectMany(page => page.Ops.FlattenClips().OfType<PdfText>()).ToArray();
            text.Where(item => item.Text.StartsWith("A", StringComparison.Ordinal))
                .Should().HaveCount(45).And.OnlyContain(item => item.Y >= firstBottom - 1 && item.Y <= 792 - firstTop);
            text.Where(item => item.Text.StartsWith("B", StringComparison.Ordinal))
                .Should().HaveCount(45).And.OnlyContain(item => item.Y >= finalBottom - 1 && item.Y <= 792 - finalTop);
            text.Single(item => item.Text == "A00").Y.Should().BeGreaterThan(792 - firstTop - 30);
            text.Single(item => item.Text == "B00").Y.Should().BeGreaterThan(792 - finalTop - 30);
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(612, 1)]
    [InlineData(612, 2)]
    [InlineData(700, 1)]
    [InlineData(700, 2)]
    public async Task Mirrored_section_margins_follow_owning_paper_and_columns(int width, int columns)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.MirrorMargins = true;
            doc.Page.MarginLeftPt = 80;
            doc.Page.MarginRightPt = 60;
            var firstPage = new PageSettings
            {
                WidthPt = width,
                MarginLeftPt = 110,
                MarginRightPt = 45,
                GutterPt = 10,
                ColumnCount = columns
            };
            doc.Blocks.Add(new Paragraph("First"));
            doc.Blocks.Add(new Paragraph("Facing")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true },
                SectionBreak = new Section(firstPage, SectionBreakKind.NextPage)
            });
            doc.Blocks.Add(new Paragraph("Final"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(1000, 5000));
            var pages = view.BuildPdfContent().Pages;
            pages.Should().HaveCount(3);
            double X(int page, string text) => pages[page].Ops.FlattenClips().OfType<PdfText>().Single(t => t.Text == text).X;
            X(0, "First").Should().BeApproximately(120, 0.1);
            X(1, "Facing").Should().BeApproximately(45, 0.1);
            X(2, "Final").Should().BeApproximately(80, 0.1);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Mirrored_margins_use_the_owning_section_on_facing_pages()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.MirrorMargins = true;
            doc.Page.MarginLeftPt = 80;
            doc.Page.MarginRightPt = 60;
            var firstPage = new PageSettings { MarginLeftPt = 110, MarginRightPt = 45 };
            var section = new Section(firstPage, SectionBreakKind.NextPage)
            {
                HeadersFooters = new SectionHeadersFooters { Header = new HeaderFooter("First header") }
            };
            doc.Blocks.Add(new Paragraph("First") { SectionBreak = section });
            doc.Blocks.Add(new Paragraph("Second"));
            doc.Blocks.Add(new Paragraph("Third")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            });
            doc.FinalSectionHeadersFooters.Header = new HeaderFooter("Final header");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 5000));
            var pages = view.BuildPdfContent().Pages;
            pages.Should().HaveCount(3);
            var labels = new[] { "First", "Second", "Third" };
            var expected = new[] { 110.0, 60.0, 80.0 };
            for (var index = 0; index < pages.Count; index++)
            {
                var text = pages[index].Ops.FlattenClips().OfType<PdfText>().ToArray();
                text.Single(item => item.Text == labels[index]).X.Should().BeApproximately(expected[index], 0.1);
                text.Single(item => item.Text == (index == 0 ? "First header" : "Final header"))
                    .X.Should().BeApproximately(expected[index], 0.1);
            }
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Mirrored_margins_preserve_page_anchored_images()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.MirrorMargins = true;
            doc.Page.MarginLeftPt = 90;
            doc.Page.MarginRightPt = 54;
            doc.Blocks.Add(new Paragraph("First"));
            var second = new Paragraph("Second")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            };
            var png = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/aX8AAAAASUVORK5CYII=");
            foreach (var anchor in new[] { HorizontalAnchor.Page, HorizontalAnchor.Margin })
            {
                var image = new InlineImage(png, 24, 24)
                {
                    Wrapping = ImageWrapping.InFront,
                    HorizontalAnchor = anchor,
                    HorizontalOffsetPt = 24,
                    VerticalAnchor = VerticalAnchor.Page,
                    VerticalOffsetPt = 120
                };
                second.Runs.Add(Run.FromImage(image));
            }
            doc.Blocks.Add(second);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var images = view.BuildPdfContent().Pages[1].Ops.FlattenClips().OfType<PdfImage>().OrderBy(image => image.X).ToArray();
            images.Should().HaveCount(2);
            images[0].X.Should().BeApproximately(24, 0.1);
            images[1].X.Should().BeApproximately(78, 0.1);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Mirrored_margins_move_body_and_header_on_facing_pages()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.MirrorMargins = true;
            doc.Page.MarginLeftPt = 90;
            doc.Page.MarginRightPt = 54;
            doc.Page.GutterPt = 12;
            doc.FinalSectionHeadersFooters.Header = new HeaderFooter("Header");
            doc.Blocks.Add(new Paragraph("First"));
            doc.Blocks.Add(new Paragraph("Second")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            });
            doc.Blocks.Add(new Paragraph("Third")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            });

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 5000));
            var pages = view.BuildPdfContent().Pages;
            pages.Should().HaveCount(3);
            var labels = new[] { "First", "Second", "Third" };
            var expected = new[] { 102.0, 54.0, 102.0 };
            for (var index = 0; index < pages.Count; index++)
            {
                var text = pages[index].Ops.FlattenClips().OfType<PdfText>().ToArray();
                text.Single(item => item.Text == labels[index]).X.Should().BeApproximately(expected[index], 0.1);
                text.Single(item => item.Text == "Header").X.Should().BeApproximately(expected[index], 0.1);
            }
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Body_wraps_and_positions_using_each_sections_horizontal_margins()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var words = string.Join(" ", Enumerable.Repeat("sample", 60));
            var firstPage = new PageSettings { MarginLeftPt = 120, MarginRightPt = 150 };
            doc.Blocks.Add(new Paragraph("FirstStart " + words)
            {
                SectionBreak = new Section(firstPage, SectionBreakKind.NextPage)
            });
            doc.Page.MarginLeftPt = 72;
            doc.Page.MarginRightPt = 72;
            doc.Blocks.Add(new Paragraph("SecondStart " + words));

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var pages = view.BuildPdfContent().Pages;
            var first = pages[0].Ops.FlattenClips().OfType<PdfText>().ToArray();
            var second = pages[1].Ops.FlattenClips().OfType<PdfText>().ToArray();
            first.Single(text => text.Text.Contains("FirstStart")).X.Should().BeApproximately(120, 0.1);
            second.Single(text => text.Text.Contains("SecondStart")).X.Should().BeApproximately(72, 0.1);
            first.Select(text => text.Y).Distinct().Count()
                .Should().BeGreaterThan(second.Select(text => text.Y).Distinct().Count());
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Headers_and_footers_use_the_owning_sections_horizontal_margins()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var firstPage = new PageSettings { MarginLeftPt = 36, MarginRightPt = 72 };
            static HeaderFooter RightFooter(double textWidthPt)
            {
                var footer = new HeaderFooter("\t\tRight footer");
                footer.Paragraphs[0].Formatting = new ParagraphFormatting
                {
                    TabStops = new[]
                    {
                        new TabStop(textWidthPt / 2, TabStopAlignment.Center),
                        new TabStop(textWidthPt, TabStopAlignment.Right),
                    },
                };
                return footer;
            }
            var firstSection = new Section(firstPage, SectionBreakKind.NextPage)
            {
                HeadersFooters = new SectionHeadersFooters
                {
                    Header = new HeaderFooter("First header"),
                    Footer = RightFooter(firstPage.WidthPt - firstPage.MarginLeftPt - firstPage.MarginRightPt)
                }
            };
            doc.Blocks.Add(new Paragraph("First body") { SectionBreak = firstSection });
            doc.Blocks.Add(new Paragraph("Second body"));
            doc.Page.MarginLeftPt = 100;
            doc.Page.MarginRightPt = 80;
            doc.FinalSectionHeadersFooters.Header = new HeaderFooter("Second header");
            doc.FinalSectionHeadersFooters.Footer = RightFooter(doc.Page.WidthPt - doc.Page.MarginLeftPt - doc.Page.MarginRightPt);

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var pages = view.BuildPdfContent().Pages;
            pages.Should().HaveCountGreaterThanOrEqualTo(2);
            var first = pages[0].Ops.FlattenClips().OfType<PdfText>().ToArray();
            var second = pages[1].Ops.FlattenClips().OfType<PdfText>().ToArray();
            first.Single(text => text.Text == "First header").X.Should().BeApproximately(36, 0.1);
            second.Single(text => text.Text == "Second header").X.Should().BeApproximately(100, 0.1);
            var firstRight = first.Single(text => text.Text == "Right footer").X;
            var secondRight = second.Single(text => text.Text == "Right footer").X;
            (firstRight - secondRight).Should().BeApproximately(8, 0.5);
        });
        ran.Should().BeTrue();
    }
}
