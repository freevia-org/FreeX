using Free.Shared.AppServices.Printing;
using Free.Shared.Pdf;
using FreeW.App.Presentation.Shell;

namespace FreeW.App.Presentation.Tests;

public sealed class FreeWFixedLayoutPdfPlannerTests
{
    [Fact]
    public void Apply_RemapsOnlyOutlinesOnSelectedPages()
    {
        var properties = new PdfDocumentProperties(Title: "Report")
        {
            Outlines = [new("First", 0), new("Second", 1) { X = 10, Y = 20, Level = 2 }, new("Third", 2), new("Fourth", 3)]
        };
        var document = new PdfContentDocument(
            Enumerable.Range(0, 4).Select(_ => new PdfContentPage(600, 800, [])).ToArray(), properties);

        var result = FreeWFixedLayoutPdfPlanner.Apply(document,
            new PrintSelection(PageRange: PrintPageRange.Between(2, 3)));

        result.Properties!.Title.Should().Be("Report");
        result.Properties.Outlines.Should().Equal(new PdfOutlineEntry("Second", 0) { X = 10, Y = 20, Level = 2 }, new PdfOutlineEntry("Third", 1));
        properties.Outlines.Should().HaveCount(4);
    }

    [Fact]
    public void Apply_RotatesOutlineDestinationsWithThePage()
    {
        var document = new PdfContentDocument([new PdfContentPage(600, 800, [])],
            new PdfDocumentProperties { Outlines = [new("Heading", 0) { Level = 1, X = 10, Y = 20 }] });
        var result = FreeWFixedLayoutPdfPlanner.Apply(document, new PrintSelection(Orientation: PrintOrientation.Landscape));
        result.Properties!.Outlines.Should().Equal(new PdfOutlineEntry("Heading", 0) { Level = 1, X = 780, Y = 10 });
    }

    [Fact]
    public void Apply_SelectsRequestedPages_AndRotatesOnlyOrientationMismatches()
    {
        var firstOp = new PdfLine(1, 2, 3, 4, PdfColor.Black, 1);
        var secondOp = new PdfLine(5, 6, 7, 8, PdfColor.Black, 1);
        var thirdOp = new PdfLine(9, 10, 11, 12, PdfColor.Black, 1);
        var properties = new PdfDocumentProperties(Title: "Print job");
        var document = new PdfContentDocument(
            [
                new PdfContentPage(600, 800, [firstOp]),
                new PdfContentPage(500, 700, [secondOp], [new PdfLinkOverlay(1, 2, 3, 4, "https://example.com")]),
                new PdfContentPage(900, 600, [thirdOp]),
            ],
            properties);

        var result = FreeWFixedLayoutPdfPlanner.Apply(
            document,
            new PrintSelection(
                PageRange: PrintPageRange.Between(2, 3),
                Orientation: PrintOrientation.Landscape));

        result.Properties.Should().BeSameAs(properties);
        result.Pages.Should().HaveCount(2);
        result.Pages[0].WidthPoints.Should().Be(700);
        result.Pages[0].HeightPoints.Should().Be(500);
        result.Pages[0].LinkOverlays.Should().Equal(new PdfLinkOverlay(694, 1, 4, 3, "https://example.com"));
        var rotation = result.Pages[0].Ops.Should().ContainSingle().Which.Should().BeOfType<PdfRotationGroup>().Subject;
        rotation.CenterX.Should().Be(250);
        rotation.CenterY.Should().Be(250);
        rotation.RotationDegrees.Should().Be(90);
        rotation.Ops.Should().ContainSingle().Which.Should().BeSameAs(secondOp);

        result.Pages[1].Should().BeSameAs(document.Pages[2], "an already-landscape page needs no transform");
    }

    [Theory]
    [InlineData(600, 800, PrintOrientation.Landscape)]
    [InlineData(800, 600, PrintOrientation.Portrait)]
    public void Apply_RotatesNavigationGeometryWithThePage(double width, double height, PrintOrientation orientation)
    {
        var link = new PdfLinkOverlay(10, 20, 30, 40, null, "Jump", "chapter");
        var destination = new PdfNamedDestination("chapter", 15, 25);
        var document = new PdfContentDocument(
            [new PdfContentPage(width, height, [], [link], [destination])]);

        var page = FreeWFixedLayoutPdfPlanner.Apply(document, new PrintSelection(Orientation: orientation)).Pages.Single();

        page.WidthPoints.Should().Be(height);
        page.HeightPoints.Should().Be(width);
        page.LinkOverlays.Should().Equal(link with { X = height - 60, Y = 10, Width = 40, Height = 30 });
        page.NamedDestinations.Should().Equal(destination with { X = height - 25, Y = 15 });
    }

    [Fact]
    public void Apply_UsesSharedRangePolicyToClampBothBounds()
    {
        var document = new PdfContentDocument(
            [new PdfContentPage(600, 800, []), new PdfContentPage(600, 800, [])]);

        FreeWFixedLayoutPdfPlanner.Apply(
                document,
                new PrintSelection(PageRange: PrintPageRange.Between(2, 9)))
            .Pages.Should().ContainSingle().Which.Should().BeSameAs(document.Pages[1]);

        FreeWFixedLayoutPdfPlanner.Apply(
                document,
                new PrintSelection(PageRange: PrintPageRange.Single(3)))
            .Pages.Should().ContainSingle().Which.Should().BeSameAs(document.Pages[1]);
    }
}
