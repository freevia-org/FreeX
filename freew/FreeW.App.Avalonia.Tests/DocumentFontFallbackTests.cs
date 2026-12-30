using Free.Shared.Pdf.Skia;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentFontFallbackTests
{
    [Theory]
    [InlineData("Calibri", "Carlito", "Carlito")]
    [InlineData("Cambria", "Caladea", "Caladea")]
    [InlineData("Arial", "Liberation Sans", "Liberation Sans")]
    [InlineData("Times New Roman", "Liberation Serif", "Liberation Serif")]
    [InlineData("Courier New", "Liberation Mono", "Liberation Mono")]
    public void MissingOfficeFontsUseInstalledSubstitutes(string requested, string substitute, string expected)
    {
        var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { substitute };
        Assert.Equal(expected, SkiaTypefaceResolver.SelectFamily(requested, installed));
        installed.Add(requested);
        Assert.Equal(requested, SkiaTypefaceResolver.SelectFamily(requested, installed));
    }

    [Fact]
    public void PreferredSubstituteWinsAndUnknownNamesArePreserved()
    {
        var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Liberation Sans", "Carlito" };
        Assert.Equal("Carlito", SkiaTypefaceResolver.SelectFamily(" calibri ", installed));
        Assert.Equal("Custom Face", SkiaTypefaceResolver.SelectFamily("Custom Face", installed));
        Assert.Null(SkiaTypefaceResolver.SelectFamily(null, installed));
    }
}
