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
            var borders = pages.Select(page => page.Ops.OfType<PdfStrokeRect>().ToArray()).ToArray();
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
                return pages.SelectMany(page => page.Ops.OfType<PdfText>())
                    .OrderBy(item => item.Text, StringComparer.Ordinal).Select(item => item.Y).ToArray();
            }

            var top = Positions(PageVerticalAlignment.Top, PageVerticalAlignment.Top);
            var actual = Positions(firstAlignment, finalAlignment);
            actual.Should().HaveCount(4);
            void Check(int start, PageVerticalAlignment alignment)
            {
                var firstShift = top[start] - actual[start];
                var secondShift = top[start + 1] - actual[start + 1];
                if (alignment == PageVerticalAlignment.Top)
                {
                    firstShift.Should().BeApproximately(0, 0.1);
                    secondShift.Should().BeApproximately(0, 0.1);
                }
                else if (alignment == PageVerticalAlignment.Justified)
                {
                    firstShift.Should().BeApproximately(0, 0.1);
                    secondShift.Should().BeGreaterThan(100);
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
            var text = pages.SelectMany(page => page.Ops.OfType<PdfText>()).ToArray();
            text.Where(item => item.Text.StartsWith("A", StringComparison.Ordinal))
                .Should().HaveCount(45).And.OnlyContain(item => item.Y >= firstBottom - 1 && item.Y <= 792 - firstTop);
            text.Where(item => item.Text.StartsWith("B", StringComparison.Ordinal))
                .Should().HaveCount(45).And.OnlyContain(item => item.Y >= finalBottom - 1 && item.Y <= 792 - finalTop);
            text.Single(item => item.Text == "A00").Y.Should().BeGreaterThan(792 - firstTop - 30);
            text.Single(item => item.Text == "B00").Y.Should().BeGreaterThan(792 - finalTop - 30);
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
                var text = pages[index].Ops.OfType<PdfText>().ToArray();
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
            var images = view.BuildPdfContent().Pages[1].Ops.OfType<PdfImage>().OrderBy(image => image.X).ToArray();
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
                var text = pages[index].Ops.OfType<PdfText>().ToArray();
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
            var first = pages[0].Ops.OfType<PdfText>().ToArray();
            var second = pages[1].Ops.OfType<PdfText>().ToArray();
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
            var firstSection = new Section(firstPage, SectionBreakKind.NextPage)
            {
                HeadersFooters = new SectionHeadersFooters
                {
                    Header = new HeaderFooter("First header"),
                    Footer = new HeaderFooter("\t\tRight footer")
                }
            };
            doc.Blocks.Add(new Paragraph("First body") { SectionBreak = firstSection });
            doc.Blocks.Add(new Paragraph("Second body"));
            doc.Page.MarginLeftPt = 100;
            doc.Page.MarginRightPt = 80;
            doc.FinalSectionHeadersFooters.Header = new HeaderFooter("Second header");
            doc.FinalSectionHeadersFooters.Footer = new HeaderFooter("\t\tRight footer");

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var pages = view.BuildPdfContent().Pages;
            pages.Should().HaveCountGreaterThanOrEqualTo(2);
            var first = pages[0].Ops.OfType<PdfText>().ToArray();
            var second = pages[1].Ops.OfType<PdfText>().ToArray();
            first.Single(text => text.Text == "First header").X.Should().BeApproximately(36, 0.1);
            second.Single(text => text.Text == "Second header").X.Should().BeApproximately(100, 0.1);
            var firstRight = first.Single(text => text.Text == "Right footer").X;
            var secondRight = second.Single(text => text.Text == "Right footer").X;
            (firstRight - secondRight).Should().BeApproximately(8, 0.5);
        });
        ran.Should().BeTrue();
    }
}
