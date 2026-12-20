extern alias ProductionAvalonia;

using FluentAssertions;
using Free.Shared.Pdf;
using ProductionAvalonia::FreeX.App.Avalonia.Pdf;

namespace FreeX.App.Avalonia.Tests;

public sealed class SkiaPdfBidiTests
{
    [Fact]
    public void MacOsVisualRunsResolveMixedTextAndNumbers()
    {
        if (!OperatingSystem.IsMacOS()) return;

        using var measurer = new SkiaPdfTextMeasurer();
        var runs = measurer.GetVisualRuns("abc שלום 123", false);
        runs.Should().NotBeNull();
        runs!.Should().Equal(new PdfBidiRun(0, 4, false), new PdfBidiRun(9, 3, false), new PdfBidiRun(4, 5, true));

        var rtl = measurer.GetVisualRuns("שלום world 123", true);
        rtl.Should().NotBeNull();
        rtl!.Should().Equal(new PdfBidiRun(5, 9, false), new PdfBidiRun(0, 5, true));
    }
}
