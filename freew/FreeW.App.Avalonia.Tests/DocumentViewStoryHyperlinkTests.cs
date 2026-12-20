using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewStoryHyperlinkTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Story_links_survive_editing_and_are_followable_and_exported(bool footer)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var story = new HeaderFooter();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("First") { HyperlinkUrl = "https://first.example", HyperlinkTooltip = "First tip" });
            paragraph.Runs.Add(new Run("Second") { HyperlinkAnchor = "Target", HyperlinkTooltip = "Second tip" });
            paragraph.Runs.Add(new Run(" plain"));
            story.Paragraphs.Add(paragraph);
            if (footer) doc.FinalSectionHeadersFooters.Footer = story;
            else doc.FinalSectionHeadersFooters.Header = story;

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var first = view.HeaderFooterItemsFull.Single(item => item.Text == "First");
            string? activated = null;
            view.HyperlinkActivated += url => activated = url;
            view.FollowHyperlinkAtPointForTest(new Point(first.X + 1, first.Y + 1)).Should().BeTrue();
            activated.Should().Be("https://first.example");

            view.PlaceCaretInHeaderFooter(footer, 0, 2);
            view.InsertText("X");
            paragraph = story.Paragraphs[0];
            paragraph.Runs.Select(run => run.Text).Should().Equal("FiXrst", "Second", " plain");
            paragraph.Runs[0].HyperlinkUrl.Should().Be("https://first.example");
            paragraph.Runs[0].HyperlinkTooltip.Should().Be("First tip");
            paragraph.Runs[1].HyperlinkAnchor.Should().Be("Target");

            var links = view.BuildPdfContent().Pages.SelectMany(page => page.LinkOverlays ?? []).ToArray();
            links.Should().HaveCount(2);
            links[0].Uri.Should().Be("https://first.example");
            links[0].Tooltip.Should().Be("First tip");
            links[1].DestinationName.Should().Be("Target");
            links[1].Tooltip.Should().Be("Second tip");
            links[1].X.Should().BeGreaterThan(links[0].X);
        });
        ran.Should().BeTrue();
    }
}
