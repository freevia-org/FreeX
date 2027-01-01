using Free.Shared.AppServices.Printing;
using Free.Shared.Pdf;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Avalonia.Tests;

public sealed class PortablePrintPageSelectionTests
{
    [Theory]
    [InlineData(PresentationPrintLayoutKind.NotesPages)]
    [InlineData(PresentationPrintLayoutKind.Handouts)]
    public void PortablePackage_UsesComposedPrinterPages(PresentationPrintLayoutKind layout)
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Clear();
        for (var i = 0; i < 6; i++)
            deck.Slides.Add(new Slide());
        PrintPageRange.TryParseList("1,3", out var existing).Should().BeTrue();
        var request = new PresentationPrintRequest(layout, HandoutSlidesPerPage: 2) { OutputPageRange = existing };
        var prepared = PresentationPortablePrintPreparation.Prepare(deck, request, new(PageRange: PrintPageRange.Single(2)));
        PdfContentDocument? written = null;
        PresentationPrintOutputPackageExecutor.BuildPackage(deck, prepared,
            (_, _, _, _) => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException(),
            document => { written = document; return []; });
        written!.Pages.Should().HaveCount(1);
        prepared.OutputPageRange.Should().Be(PrintPageRange.Single(3));
    }
}
