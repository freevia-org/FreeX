using System.Drawing.Printing;
using Free.Shared.AppServices.Windows;
using Free.Shared.PageSetup;

namespace Free.Shared.AppServices.Tests;

public sealed class WindowsDefaultPaperSizeResolverTests
{
    [Theory]
    [InlineData(1, SharedPaperSize.Letter)]
    [InlineData(5, SharedPaperSize.Legal)]
    [InlineData(3, SharedPaperSize.Tabloid)]
    [InlineData(4, SharedPaperSize.Ledger)]
    [InlineData(6, SharedPaperSize.Statement)]
    [InlineData(7, SharedPaperSize.Executive)]
    [InlineData(8, SharedPaperSize.A3)]
    [InlineData(9, SharedPaperSize.A4)]
    [InlineData(11, SharedPaperSize.A5)]
    [InlineData(12, SharedPaperSize.B4)]
    [InlineData(13, SharedPaperSize.B5)]
    [InlineData(14, SharedPaperSize.Folio)]
    public void FromPaperKind_MapsNamedPaperSizes(int kind, SharedPaperSize expected)
    {
        WindowsDefaultPaperSizeResolver.FromPaperKind(kind).Should().Be(expected);
    }

    [Theory]
    [InlineData(0)] // PaperKind.Custom
    [InlineData(-1)]
    public void FromPaperKind_LeavesUnsupportedAndCustomSizesUnresolved(int kind)
    {
        WindowsDefaultPaperSizeResolver.FromPaperKind(kind).Should().BeNull();
    }

    [Fact]
    public void Resolve_MatchesTheCurrentWindowsDefaultPrinterWhenAvailable()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1))
            return;

        var settings = new PrinterSettings();
        if (!settings.IsValid)
            return;

        WindowsDefaultPaperSizeResolver.Resolve()
            .Should().Be(WindowsDefaultPaperSizeResolver.FromPaperKind(
                (int)settings.DefaultPageSettings.PaperSize.Kind));
    }
}
