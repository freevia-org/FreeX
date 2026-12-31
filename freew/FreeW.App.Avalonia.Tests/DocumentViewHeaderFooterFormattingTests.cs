using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewHeaderFooterFormattingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Long_tabbed_stories_wrap_without_losing_text(bool footer)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var right = string.Concat(Enumerable.Repeat("long tabbed text ", 35));
            var story = new HeaderFooter("Left\t" + right);
            if (footer) doc.FinalSectionHeadersFooters.Footer = story;
            else doc.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var items = view.HeaderFooterItemsFull.ToArray();
            items.Select(item => item.Y).Distinct().Count().Should().BeGreaterThan(3);
            string.Concat(items.Select(item => item.Text)).Should().Be("Left" + right);
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fields_and_inline_objects_do_not_disable_story_wrapping(bool footer)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run(string.Concat(Enumerable.Repeat("before field ", 35))));
            paragraph.Runs.Add(new Run(string.Empty) { FieldKind = RunFieldKind.PageNumber });
            paragraph.Runs.Add(Run.FromImage(new InlineImage([1], 60, 20)));
            paragraph.Runs.Add(new Run(string.Concat(Enumerable.Repeat("after image ", 35))));
            var story = new HeaderFooter();
            story.Paragraphs.Add(paragraph);
            if (footer) doc.FinalSectionHeadersFooters.Footer = story;
            else doc.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var items = view.HeaderFooterItemsFull.ToArray();
            items.Select(item => item.Y).Distinct().Count().Should().BeGreaterThan(3);
            var text = string.Concat(items.Select(item => item.Text));
            text.Should().Contain("1");
            text.Should().Contain("after image");
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Long_formatted_stories_wrap_without_losing_text(bool footer)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var first = string.Concat(Enumerable.Repeat("ordinary words ", 25));
            var second = string.Concat(Enumerable.Repeat("bold words ", 25));
            var paragraph = new Paragraph { Formatting = ParagraphFormatting.Default with { IndentLeftPt = 12 } };
            paragraph.Runs.Add(new Run(first));
            paragraph.Runs.Add(new Run(second, RunFormatting.Default with { Bold = true }));
            var story = new HeaderFooter();
            story.Paragraphs.Add(paragraph);
            if (footer) doc.FinalSectionHeadersFooters.Footer = story;
            else doc.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var items = view.HeaderFooterItemsFull.ToArray();
            items.Select(item => item.Y).Distinct().Count().Should().BeGreaterThan(2);
            string.Concat(items.Select(item => item.Text)).Should().Be(first + second);
            var pdf = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
            string.Concat(pdf.Select(op => op.Text)).Should().Contain("ordinary words");
            items.Where(item => item.Text.Contains("bold words")).Should().NotBeEmpty();
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tabbed_story_starts_at_the_authored_indent(bool footer)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            (double First, double Second, double PdfFirst) Measure(double indent, double firstIndent)
            {
                var doc = TextDocument.CreateEmpty();
                var story = new HeaderFooter("Left\tRight");
                story.Paragraphs[0].Formatting = ParagraphFormatting.Default with
                {
                    IndentLeftPt = indent, FirstLineIndentPt = firstIndent
                };
                if (footer) doc.FinalSectionHeadersFooters.Footer = story;
                else doc.FinalSectionHeadersFooters.Header = story;
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(816, 4000));
                var items = view.HeaderFooterItemsFull;
                var pdf = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
                    .Single(op => op.Text == "Left");
                return (items.Single(item => item.Text == "Left").X,
                    items.Single(item => item.Text == "Right").X, pdf.X);
            }
            var baseline = Measure(0, 0);
            var indented = Measure(12, 6);
            (indented.First - baseline.First).Should().BeApproximately(24, 0.1);
            (indented.Second - baseline.Second).Should().BeApproximately(0, 0.1);
            (indented.PdfFirst - baseline.PdfFirst).Should().BeApproximately(18, 0.1);
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Story_paragraph_indents_apply_to_screen_and_pdf(bool footer)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var story = new HeaderFooter("First\nSecond");
            story.Paragraphs[0].Formatting = ParagraphFormatting.Default with
            {
                IndentLeftPt = 24, IndentRightPt = 12, FirstLineIndentPt = 18
            };
            if (footer) doc.FinalSectionHeadersFooters.Footer = story;
            else doc.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var items = view.HeaderFooterItemsFull.Where(item => item.Text is "First" or "Second").ToArray();
            items.Should().HaveCount(2);
            (items[0].X - items[1].X).Should().BeApproximately(24, 0.1);
            var pdf = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
                .Where(op => op.Text is "First" or "Second").ToArray();
            pdf.Should().HaveCount(2);
            (pdf[0].X - pdf[1].X).Should().BeApproximately(18, 0.1);
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, VerticalAlign.Superscript)]
    [InlineData(false, VerticalAlign.Subscript)]
    [InlineData(true, VerticalAlign.Superscript)]
    [InlineData(true, VerticalAlign.Subscript)]
    public async Task Script_segments_use_scaled_widths_in_headers_and_footers(bool footer, VerticalAlign alignment)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var paragraph = new Paragraph();
            var format = RunFormatting.Default with { FontSizePt = 18 };
            paragraph.Runs.Add(new Run("Script", format with { VerticalAlign = alignment }));
            paragraph.Runs.Add(new Run("Script", format));
            paragraph.Runs.Add(new Run("Tail", format with { Italic = true }));
            var story = new HeaderFooter();
            story.Paragraphs.Add(paragraph);
            if (footer) doc.FinalSectionHeadersFooters.Footer = story;
            else doc.FinalSectionHeadersFooters.Header = story;

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var items = view.HeaderFooterItemsFull.Where(item => item.Text is "Script" or "Tail")
                .OrderBy(item => item.X).ToArray();
            items.Should().HaveCount(3);
            var ratio = (items[1].X - items[0].X) / (items[2].X - items[1].X);
            ratio.Should().BeInRange(0.53, 0.64);
            var pdf = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
                .Where(op => op.Text is "Script" or "Tail").OrderBy(op => op.X).ToArray();
            pdf.Should().HaveCount(3);
            ((pdf[1].X - pdf[0].X) / (pdf[2].X - pdf[1].X)).Should().BeInRange(0.53, 0.64);
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, TextAlignment.Center)]
    [InlineData(true, TextAlignment.Right)]
    public async Task Formatted_story_segments_are_preserved_and_aligned(bool footer, TextAlignment alignment)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var paragraph = new Paragraph { Formatting = ParagraphFormatting.Default with { Alignment = alignment } };
            paragraph.Runs.Add(new Run("First "));
            paragraph.Runs.Add(new Run("bold", RunFormatting.Default with { Bold = true }));
            paragraph.Runs.Add(new Run(" last"));
            var story = new HeaderFooter();
            story.Paragraphs.Add(paragraph);
            if (footer) doc.FinalSectionHeadersFooters.Footer = story;
            else doc.FinalSectionHeadersFooters.Header = story;

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var items = view.HeaderFooterItemsFull;
            items.Select(item => item.Text).Should().Equal("First ", "bold", " last");
            items[0].X.Should().BeGreaterThan(0);
            items[1].X.Should().BeGreaterThan(items[0].X);
            items[2].X.Should().BeGreaterThan(items[1].X);
            items.Select(item => item.Y).Distinct().Should().ContainSingle();

            var text = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
                .Where(op => op.Text is "First " or "bold" or " last").ToArray();
            text.Should().HaveCount(3);
            text[1].X.Should().BeGreaterThan(text[0].X);
            text[2].X.Should().BeGreaterThan(text[1].X);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Single_centered_header_uses_its_aligned_position_in_pdf()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var story = new HeaderFooter("Centered header");
            story.Paragraphs[0].Formatting = ParagraphFormatting.Default with { Alignment = TextAlignment.Center };
            doc.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var text = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
                .Single(op => op.Text == "Centered header");
            text.X.Should().BeGreaterThan(doc.Page.MarginLeftPt);
        });
        ran.Should().BeTrue();
    }
}
