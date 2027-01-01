using System.IO;
using System.Windows;
using System.Windows.Documents;
using Free.Shared.AppServices.Printing;
using FreeP.App.Compositor;
using FreeP.App.Host;

namespace FreeP.App.Host.Tests;

public sealed class WpfPresentationPrintServiceTests
{
    [StaTheory]
    [InlineData(PresentationPrintLayoutKind.NotesPages)]
    [InlineData(PresentationPrintLayoutKind.Handouts)]
    public void BuildPageSource_UsesComposedPrinterPages(PresentationPrintLayoutKind layout)
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Clear();
        for (var i = 0; i < 6; i++)
            deck.Slides.Add(new Slide());
        PrintPageRange.TryParseList("1,3", out var existing).Should().BeTrue();
        var request = new PresentationPrintRequest(layout, HandoutSlidesPerPage: 2) { OutputPageRange = existing };
        var prepared = PresentationPortablePrintPreparation.Prepare(deck, request, new(PageRange: PrintPageRange.Single(2)));
        prepared.OutputPageRange.Should().Be(PrintPageRange.Single(3));
        WpfPresentationPrintService.BuildPageSource(deck, prepared).Pages.Should().HaveCount(1);
    }

    [Fact]
    public void CapabilityDetection_ReturnsCanonicalPresentationContract()
    {
        var capability = WpfPresentationPrintService.DetectCapabilities();

        capability.HostName.Should().Be("WPF print host");
        if (!capability.CanOpenNativePrintDialog)
            capability.UnavailableReason.Should().NotBeNullOrWhiteSpace();

        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx");
        File.ReadAllText(Path.Combine(root, "freep", "FreeP.App.Host", "WpfPresentationPrintService.cs"))
            .Should().NotContain("WpfNativePrintCapability");
    }

    [StaFact]
    public void BuildPageSource_FullPageSlides_ProducesRasterPages()
    {
        var source = WpfPresentationPrintService.BuildPageSource(
            Presentation.CreateEmpty(),
            new PresentationPrintRequest(PresentationPrintLayoutKind.FullPageSlides));

        AssertRasterPageSource(source);
    }

    [StaFact]
    public void BuildPageSource_NotesPages_ProducesRasterPages()
    {
        var source = WpfPresentationPrintService.BuildPageSource(
            Presentation.CreateEmpty(),
            new PresentationPrintRequest(PresentationPrintLayoutKind.NotesPages));

        AssertRasterPageSource(source);
    }

    [StaFact]
    public void BuildPageSource_Handouts_ProducesRasterPages()
    {
        var source = WpfPresentationPrintService.BuildPageSource(
            Presentation.CreateEmpty(),
            new PresentationPrintRequest(
                PresentationPrintLayoutKind.Handouts,
                HandoutSlidesPerPage: 2));

        AssertRasterPageSource(source);
    }

    [StaFact]
    public void RasterPagePaginator_ExposesEveryRasterPageAsPrintableDocumentPage()
    {
        var source = WpfPresentationPrintService.BuildPageSource(
            Presentation.CreateEmpty(),
            new PresentationPrintRequest(PresentationPrintLayoutKind.FullPageSlides));
        var paginator = new WpfRasterPagePaginator(source.Pages, new Size(600, 400));

        paginator.IsPageCountValid.Should().BeTrue();
        paginator.PageCount.Should().Be(source.Pages.Count);
        paginator.GetPage(0).Should().NotBe(DocumentPage.Missing);
    }

    private static void AssertRasterPageSource(WpfPrintPageSource source)
    {
        source.Pages.Should().NotBeEmpty();
        source.Pages.Should().OnlyContain(page => page.Length > 0);
        source.PageWidthPoints.Should().BeGreaterThan(0);
        source.PageHeightPoints.Should().BeGreaterThan(0);
    }
}
