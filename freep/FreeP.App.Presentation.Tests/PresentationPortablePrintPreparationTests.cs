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
    public void Unsupported_orientation_is_not_silently_ignored()
    {
        var act = () => PresentationPortablePrintPreparation.Prepare(Deck(),
            new(PresentationPrintLayoutKind.FullPageSlides), new(Orientation: PrintOrientation.Landscape));
        act.Should().Throw<NotSupportedException>();
    }
}
