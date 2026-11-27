using System.Security.Cryptography;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using SkiaSharp;

namespace FreeW.App.Avalonia.Tests;

public sealed class CambriaDocumentFontFallbackTests
{
    private static HeadlessUnitTestSession Session =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData("Cambria")]
    [InlineData("cambria")]
    [InlineData(" CAMBRIA ")]
    public void ExactCambriaTriesInstalledFamilyBeforeBundledLegacyCaladea(string family)
    {
        DocumentFontFamilyResolver.Resolve(family).Should().Be(
            new FontFamily("Cambria, avares://FreeW/Assets/Fonts/Caladea#Caladea, " + FontFamily.DefaultFontFamilyName));
        DocumentFontFamilyResolver.Resolve(family).FamilyNames.Should().Equal("Cambria", "Caladea", FontFamily.DefaultFontFamilyName);
    }

    [Theory]
    [InlineData(PdfFontFace.Regular, "d2f6cad33f191e65b68bd74e6d4f7708080a41b32db635866109df3090265d91", 400, false)]
    [InlineData(PdfFontFace.Bold, "74eda4fc5ffba0d8dc4aa76d41499f5ab76168d9ed6141c6417064c6244db9b6", 700, false)]
    [InlineData(PdfFontFace.Italic, "9c968bf60ba1e851cdfea77c71e3540c57792f77482dd241acc29d1425569c4e", 400, true)]
    [InlineData(PdfFontFace.BoldItalic, "f47a35ad6cd0efa9914d93f9d03c93e30c55da43674bccfabac73b3c0d522c01", 700, true)]
    public Task SelectedLegacyCaladeaOpensFourFreshUnmodifiedRealFaces(PdfFontFace face, string hash, int weight, bool italic) => Session.Dispatch(() =>
    {
        using var first = FreeWAvaloniaPdfFontSource.OpenResolvedFamily(" CAMBRIA ", face, "caladea");
        using var second = FreeWAvaloniaPdfFontSource.OpenResolvedFamily("Cambria", face, "Caladea");
        first.Should().NotBeNull(); second.Should().NotBeNull().And.NotBeSameAs(first);
        first!.Position.Should().Be(0); second!.Position.Should().Be(0);
        Convert.ToHexStringLower(SHA256.HashData(first)).Should().Be(hash);
        Convert.ToHexStringLower(SHA256.HashData(second)).Should().Be(hash);
        first.Position = 0;
        using var typeface = SKTypeface.FromStream(first);
        typeface.FamilyName.Should().Be("Caladea"); typeface.FontStyle.Weight.Should().Be(weight);
        typeface.FontStyle.Slant.Should().Be(italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
    }, CancellationToken.None);

    [Theory]
    [InlineData("Cambria", "Cambria")]
    [InlineData("Cambria", "Helvetica")]
    [InlineData("Cambria", "Carlito")]
    [InlineData("Cambria", null)]
    [InlineData("Calibri", "Caladea")]
    [InlineData("Cambria Math", "Caladea")]
    [InlineData("Cambria, Arial", "Caladea")]
    [InlineData("Arial", "Caladea")]
    [InlineData(null, "Caladea")]
    public void InstalledOrUnrelatedSelectionsKeepTheirExistingSystemResolution(string? authored, string? selected) =>
        FreeWAvaloniaPdfFontSource.OpenResolvedFamily(authored, PdfFontFace.BoldItalic, selected).Should().BeNull();

    [Theory]
    [InlineData("Cambria Math")]
    [InlineData("Cambria, Arial")]
    [InlineData("Aptos")]
    [InlineData("Arial")]
    [InlineData("Example custom family")]
    public void FallbackDoesNotRewriteExplicitChainsMathOrOtherRequests(string family) =>
        DocumentFontFamilyResolver.Resolve(family).Should().Be(new FontFamily(family));

    [Fact]
    public Task SelectedFaceLookupUsesTheSameCompositeAndRealRequestedStyle() => Session.Dispatch(() =>
    {
        using var source = FreeWAvaloniaPdfFontSource.OpenCore("Cambria", PdfFontFace.BoldItalic, () => { }, face =>
        {
            face.FontFamily.FamilyNames.Should().Equal("Cambria", "Caladea", FontFamily.DefaultFontFamilyName);
            face.Weight.Should().Be(FontWeight.Bold); face.Style.Should().Be(FontStyle.Italic);
            return "Caladea";
        });
        source.Should().NotBeNull();
        using var installed = FreeWAvaloniaPdfFontSource.OpenCore("Cambria", PdfFontFace.BoldItalic, () => { }, _ => "Cambria");
        installed.Should().BeNull();
    }, CancellationToken.None);

    [Theory]
    [InlineData("Cambria")]
    [InlineData("cambria")]
    [InlineData(" CAMBRIA ")]
    public void BundledPhysicalFaceRetainsItsExactAuthoredRequestForPdfSourceSelection(string authored) =>
        DocumentFontFamilyResolver.PdfFamilyForSelectedGlyphs(authored, "Caladea").Should().Be(authored);

    [Theory]
    [InlineData("Cambria", "Cambria")]
    [InlineData("Cambria", "Helvetica")]
    [InlineData("Cambria", "PingFang SC")]
    [InlineData("Cambria", "Apple Color Emoji")]
    [InlineData("Caladea", "Caladea")]
    [InlineData("Cambria, Arial", "Caladea")]
    [InlineData("Cambria Math", "Caladea")]
    [InlineData("Calibri", "Carlito")]
    [InlineData(null, "Caladea")]
    public void PhysicalInstalledFallbackExplicitAndUnrelatedFacesAreNotRebound(string? authored, string selected) =>
        DocumentFontFamilyResolver.PdfFamilyForSelectedGlyphs(authored, selected).Should().Be(selected);

    [Fact]
    public void UnavailableFontServicesDeclineBeforeNativeFaceLookup()
    {
        using var source = FreeWAvaloniaPdfFontSource.OpenCore("Cambria", PdfFontFace.Regular,
            () => throw new InvalidOperationException("No font services"),
            _ => throw new InvalidOperationException("Must not resolve a face"));
        source.Should().BeNull();
    }
}
