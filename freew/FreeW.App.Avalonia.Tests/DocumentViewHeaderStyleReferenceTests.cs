using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewHeaderStyleReferenceTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task HeaderAndFooterResolveThePhysicalPageHeading(bool footer, bool last)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("First") { StyleId = "Heading1" });
            document.Blocks.Add(new Paragraph("Second") { StyleId = "Heading1" });
            document.Blocks.Add(new Paragraph("Third")
            {
                StyleId = "Heading1",
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            });
            var story = new HeaderFooter();
            story.Paragraphs.Clear();
            var paragraph = new Paragraph();
            var field = Run.ComplexFieldRun(last ? @" STYLEREF 1 \l " : " STYLEREF 1 ", "cached");
            paragraph.Runs.Add(field);
            story.Paragraphs.Add(paragraph);
            if (footer)
                document.FinalSectionHeadersFooters.Footer = story;
            else
                document.FinalSectionHeadersFooters.Header = story;

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 4000));
            view.HeaderFooterItems.Select(item => item.Text).Should()
                .Equal(last ? "Second" : "First", "Third");
            field.Text.Should().Be("cached");
        });
        ran.Should().BeTrue();
    }
}
