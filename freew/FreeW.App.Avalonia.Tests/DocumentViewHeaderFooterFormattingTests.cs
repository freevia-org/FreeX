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
