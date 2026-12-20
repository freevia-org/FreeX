using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewSectionStoryGeometryTests
{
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
