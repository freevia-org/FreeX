using Free.Shared.AppServices.Printing;
using Free.Shared.Pdf;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class PresentationPortablePrintPreparationTests
{
    private static Presentation Deck()
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Clear();
        for (var i = 0; i < 4; i++)
            deck.Slides.Add(new Slide());
        return deck;
    }

    [Fact]
    public void Full_page_selection_maps_output_pages_to_slides_and_preserves_copies()
    {
        var prepared = PresentationPortablePrintPreparation.Prepare(Deck(),
            new(PresentationPrintLayoutKind.FullPageSlides),
            new(Copies: 2, PageRange: PrintPageRange.Between(2, 3), Collate: false));

        prepared.SlideRange!.Kind.Should().Be(PresentationSlideRangeKind.SelectedSlides);
        prepared.SlideRange.SelectedSlideNumbers.Should().Equal(2, 3);
        prepared.Copies.Should().Be(2);
        prepared.Collate.Should().BeFalse();
    }

    [Theory]
    [InlineData(PresentationPrintLayoutKind.FullPageSlides, 5)]
    [InlineData(PresentationPrintLayoutKind.Handouts, 5)]
    [InlineData(PresentationPrintLayoutKind.NotesPages, 5)]
    public void Out_of_bounds_pages_are_rejected(PresentationPrintLayoutKind layout, int page)
    {
        var act = () => PresentationPortablePrintPreparation.Prepare(Deck(), new(layout),
            new(PageRange: PrintPageRange.Single(page)));
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(PresentationPrintLayoutKind.Handouts)]
    [InlineData(PresentationPrintLayoutKind.NotesPages)]
    public void Selected_output_pages_preserve_the_original_layout(PresentationPrintLayoutKind layout)
    {
        var deck = Deck();
        for (var i = 0; i < 4; i++)
            deck.Slides.Add(new Slide());
        var notes = new TextBody();
        foreach (var i in Enumerable.Range(1, 60))
        {
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run { Text = $"Speaker note line number {i} with enough words to be realistic." });
            notes.Paragraphs.Add(paragraph);
        }
        deck.Slides[0].Notes = notes;
        var request = new PresentationPrintRequest(layout, HandoutSlidesPerPage: 2);
        var original = layout == PresentationPrintLayoutKind.Handouts
            ? PresentationHandoutPdfExporter.BuildDocument(deck, new(request))
            : PresentationNotesPagePdfExporter.BuildDocument(deck, new(request));
        PrintPageRange.TryParseList("2,4", out var range).Should().BeTrue();
        var prepared = PresentationPortablePrintPreparation.Prepare(deck, request, new(PageRange: range));
        PdfContentDocument? written = null;
        PresentationPrintOutputPackageExecutor.BuildPackage(deck, prepared,
            (_, _, _, _) => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException(),
            document => { written = document; return []; });

        written!.Pages.Should().HaveCount(2);
        for (var i = 0; i < 2; i++)
        {
            var expected = original.Pages[(i + 1) * 2 - 1];
            written.Pages[i].WidthPoints.Should().Be(expected.WidthPoints);
            written.Pages[i].HeightPoints.Should().Be(expected.HeightPoints);
            written.Pages[i].Ops.OfType<PdfText>().Select(t => t.Text)
                .Should().Equal(expected.Ops.OfType<PdfText>().Select(t => t.Text));
        }
    }

    [Fact]
    public void Cancelled_preparation_does_not_render()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var act = () => PresentationPortablePrintPreparation.Prepare(Deck(),
            new(PresentationPrintLayoutKind.NotesPages), new(PageRange: PrintPageRange.Single(1)), cancellation.Token);
        act.Should().Throw<OperationCanceledException>();
    }

    [Fact]
    public void Native_orientation_is_preserved_in_prepared_request()
    {
        var prepared = PresentationPortablePrintPreparation.Prepare(Deck(),
            new(PresentationPrintLayoutKind.FullPageSlides), new(Orientation: PrintOrientation.Landscape));
        prepared.Orientation.Should().Be(PrintOrientation.Landscape);
    }

    [Theory]
    [InlineData(PrintOrientation.Portrait, PresentationPrintScaling.Fit, 600, 800, 600, 300, 250)]
    [InlineData(PrintOrientation.Landscape, PresentationPrintScaling.Fit, 800, 600, 800, 400, 100)]
    [InlineData(PrintOrientation.Portrait, PresentationPrintScaling.ActualSize, 600, 800, 1000, 500, 150)]
    public void Placement_respects_paper_orientation_and_scaling(PrintOrientation orientation,
        PresentationPrintScaling scaling, double width, double height, double contentWidth,
        double contentHeight, double top)
    {
        var placement = PresentationPrintPageLayout.Plan(1000, 500, new(600, 800), orientation, scaling);
        placement.PageWidth.Should().Be(width);
        placement.PageHeight.Should().Be(height);
        placement.Width.Should().Be(contentWidth);
        placement.Height.Should().Be(contentHeight);
        placement.Y.Should().Be(top);
    }

    [Fact]
    public void Invalid_paper_is_rejected()
    {
        var act = () => PresentationPrintPageLayout.Plan(100, 50, new(double.NaN, 20),
            PrintOrientation.Document, PresentationPrintScaling.Fit);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Selected_paper_and_scaling_reach_output_pages()
    {
        var deck = Deck();
        var selection = new PrintSelection(Orientation: PrintOrientation.Landscape)
        {
            Paper = new(612, 792), Scaling = PrintPageScaling.ActualSize
        };
        var prepared = PresentationPortablePrintPreparation.Prepare(deck,
            new(PresentationPrintLayoutKind.Handouts, HandoutSlidesPerPage: 2), selection);
        PdfContentDocument? written = null;
        PresentationPrintOutputPackageExecutor.BuildPackage(deck, prepared,
            (_, _, _, _) => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException(),
            document => { written = document; return []; });
        written!.Pages.Should().OnlyContain(p => p.WidthPoints == 792 && p.HeightPoints == 612);
        prepared.Scaling.Should().Be(PresentationPrintScaling.ActualSize);
    }

    [Fact]
    public void Placement_maps_link_geometry_with_content()
    {
        var page = new PdfContentPage(100, 50, [], [new PdfLinkOverlay(10, 5, 20, 10, "https://example.com")]);
        var result = PresentationPrintPageLayout.Apply(new([page]),
            new(PresentationPrintLayoutKind.FullPageSlides) { Paper = new(200, 200) });
        result.Pages[0].LinkOverlays![0].Should().Be(new PdfLinkOverlay(20, 60, 40, 20, "https://example.com"));
    }

    [Fact]
    public void Prepared_paper_is_sent_to_cups_without_a_second_scaling_pass()
    {
        var selection = new PrintSelection("Office", Orientation: PrintOrientation.Landscape)
        {
            Paper = new(612, 792)
        };
        var handoff = PortablePrintSelectionHandoffPlanner.Build(selection, PrintRangeAndOrientationHandling.PreparedPdf);
        var command = CupsPrintCommandPlanner.Submit("output.pdf", handoff.SubmissionSelection, "Office");
        command.Arguments.Should().Contain("media=Custom.612x792pt").And.Contain("print-scaling=none");
    }
}
