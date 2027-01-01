using Free.Shared.AppServices.Printing;
using Free.Shared.Pdf;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class PresentationPortablePrintPreparationTests
{
    [Theory]
    [InlineData(PresentationPrintLayoutKind.FullPageSlides)]
    [InlineData(PresentationPrintLayoutKind.NotesPages)]
    [InlineData(PresentationPrintLayoutKind.Handouts)]
    public void Printer_ranges_are_relative_to_the_already_selected_output(PresentationPrintLayoutKind layout)
    {
        var deck = Deck();
        for (var i = 0; i < 4; i++)
            deck.Slides.Add(new Slide());
        PrintPageRange.TryParseList("1,3-4", out var existing).Should().BeTrue();
        var request = new PresentationPrintRequest(layout, HandoutSlidesPerPage: 2) { OutputPageRange = existing };
        var prepared = PresentationPortablePrintPreparation.Prepare(deck, request,
            new(PageRange: PrintPageRange.Between(2, 3)));
        prepared.OutputPageRange.Should().Be(PrintPageRange.Between(3, 4));
        prepared.SlideRange.Should().BeNull();
        PresentationPortablePrintPreparation.Prepare(deck, request, new()).OutputPageRange.Should().Be(existing);
        var invalid = () => PresentationPortablePrintPreparation.Prepare(deck, request,
            new(PageRange: PrintPageRange.Single(4)));
        invalid.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Printer_selection_preserves_discontinuous_original_pages()
    {
        PrintPageRange.TryParseList("1,3-4", out var existing).Should().BeTrue();
        var prepared = PresentationPortablePrintPreparation.Prepare(Deck(),
            new(PresentationPrintLayoutKind.FullPageSlides) { OutputPageRange = existing },
            new(PageRange: PrintPageRange.Between(1, 2)));
        prepared.OutputPageRange!.PageList.Should().Be("1,3");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Full_slide_output_ranges_apply_with_and_without_paper(bool usePaper)
    {
        PrintPageRange.TryParseList("1,3-4", out var range).Should().BeTrue();
        var request = new PresentationPrintRequest(PresentationPrintLayoutKind.FullPageSlides)
        {
            OutputPageRange = range,
            Paper = usePaper ? new(612, 792) : null
        };
        var pages = new List<byte>();
        PresentationPrintOutputPackageExecutor.BuildPackage(Deck(), request,
            (_, index, _, _) => [(byte)(index + 1)],
            raster => { pages.AddRange(raster.Pages.Select(p => p.ImageBytes[0])); return []; },
            document =>
            {
                pages.AddRange(document.Pages.Select(p => p.Ops.OfType<PdfClipGroup>().Single()
                    .Ops.OfType<PdfImage>().Single().ImageBytes[0]));
                return [];
            });
        pages.Should().Equal(1, 3, 4);
    }

    [Fact]
    public void Output_ranges_reject_pages_outside_the_document()
    {
        var act = () => PresentationPrintOutputPages.Resolve(PrintPageRange.Between(2, 5), 4);
        act.Should().Throw<ArgumentOutOfRangeException>();
        PrintPageRange.TryParseList("1,5", out var range).Should().BeTrue();
        var list = () => PresentationPrintOutputPages.Resolve(range!, 4);
        list.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Explicit_fit_overrides_previous_actual_size_setting()
    {
        var request = new PresentationPrintRequest(PresentationPrintLayoutKind.FullPageSlides)
            { Scaling = PresentationPrintScaling.ActualSize };
        PresentationPortablePrintPreparation.Prepare(Deck(), request, new()).Scaling
            .Should().Be(PresentationPrintScaling.Fit);
    }

    private static Presentation Deck()
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Clear();
        for (var i = 0; i < 4; i++)
            deck.Slides.Add(new Slide());
        return deck;
    }

    [Theory]
    [InlineData(PresentationPrintLayoutKind.FullPageSlides)]
    [InlineData(PresentationPrintLayoutKind.NotesPages)]
    [InlineData(PresentationPrintLayoutKind.Handouts)]
    public void Frames_survive_preparation_and_render_without_changing_pagination(PresentationPrintLayoutKind layout)
    {
        var deck = Deck();
        var request = new PresentationPrintRequest(layout, HandoutSlidesPerPage: 2);
        PdfContentDocument Render(bool frame)
        {
            var prepared = PresentationPortablePrintPreparation.Prepare(deck,
                request with { FrameSlides = frame }, new(PageRange: PrintPageRange.Single(2)));
            prepared.FrameSlides.Should().Be(frame);
            PdfContentDocument? result = null;
            PresentationPrintOutputPackageExecutor.BuildPackage(deck, prepared,
                (_, _, _, _) => [1],
                raster => { result = new(raster.Pages.Select(p => new PdfContentPage(p.WidthPoints, p.HeightPoints, [])).ToArray()); return []; },
                document => { result = document; return []; });
            return result!;
        }

        var plain = Render(false);
        var framed = Render(true);
        framed.Pages.Should().HaveCount(1);
        plain.Pages.Should().HaveCount(1);
        framed.Pages[0].WidthPoints.Should().Be(plain.Pages[0].WidthPoints);
        framed.Pages[0].HeightPoints.Should().Be(plain.Pages[0].HeightPoints);
        framed.Pages[0].Ops.OfType<PdfStrokeRect>().Count()
            .Should().Be(plain.Pages[0].Ops.OfType<PdfStrokeRect>().Count() +
                (layout == PresentationPrintLayoutKind.Handouts ? 2 : 1),
                "each slide on the selected page gets one frame");
    }

    [Fact]
    public void Full_page_frame_stays_inside_slide_bounds()
    {
        var document = PresentationPrintSlideFrames.Compose(
            new PdfRasterDocument([new PdfRasterPage(720, 405, [1])]));
        var frame = document.Pages.Single().Ops.OfType<PdfStrokeRect>().Single();
        frame.X.Should().Be(0.25);
        frame.Y.Should().Be(0.25);
        frame.Width.Should().Be(719.5);
        frame.Height.Should().Be(404.5);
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
