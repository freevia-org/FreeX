using Free.Shared.AppServices.Printing;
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
    [InlineData(PresentationPrintLayoutKind.Handouts, 1)]
    [InlineData(PresentationPrintLayoutKind.NotesPages, 1)]
    public void Unsupported_or_out_of_bounds_pages_are_rejected(PresentationPrintLayoutKind layout, int page)
    {
        var act = () => PresentationPortablePrintPreparation.Prepare(Deck(), new(layout),
            new(PageRange: PrintPageRange.Single(page)));
        act.Should().Throw<Exception>();
    }

    [Fact]
    public void Unsupported_orientation_is_not_silently_ignored()
    {
        var act = () => PresentationPortablePrintPreparation.Prepare(Deck(),
            new(PresentationPrintLayoutKind.FullPageSlides), new(Orientation: PrintOrientation.Landscape));
        act.Should().Throw<NotSupportedException>();
    }
}
