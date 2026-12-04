namespace FreeW.Core.Model.Tests;

public sealed class DocumentThemePaletteTests
{
    private static ThemeColorScheme Foreign => new(
        "102030", "F0F1F2", "203040", "E0E1E2", "116699", "227744",
        "883355", "AA6633", "556677", "668899", "1234AB", "7654AB");

    [Fact]
    public void ImportedTwelveSlotPaletteIsTheSingleAuthority()
    {
        var theme = DocumentTheme.InferPreset(Foreign, "Cambria", "Calibri");
        theme.ColorScheme.Should().Be(Foreign);
        theme.PrimaryColorHex.Should().Be("#116699");
        theme.HeadingColorHex.Should().Be("#227744");
        theme.HeadingAccentColorHex.Should().Be("#883355");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void LegacyColorSetterUpdatesOnlyItsPaletteSlotAndLeavesTheOriginalIndependent(int slot)
    {
        var original = DocumentTheme.InferPreset(Foreign, "Cambria", "Calibri");
        var edited = slot switch
        {
            1 => original with { PrimaryColorHex = "#abcdef" },
            2 => original with { HeadingColorHex = "#abcdef" },
            _ => original with { HeadingAccentColorHex = "#abcdef" },
        };
        edited.ColorScheme.Should().Be(slot switch
        {
            1 => Foreign with { Accent1 = "ABCDEF" },
            2 => Foreign with { Accent2 = "ABCDEF" },
            _ => Foreign with { Accent3 = "ABCDEF" },
        });
        original.ColorScheme.Should().Be(Foreign);
    }

    [Fact]
    public void ApplyColorsCopiesAllTwelveSlotsWhileFontAndEffectEditsKeepThem()
    {
        var source = DocumentTheme.InferPreset(Foreign, "Cambria", "Calibri");
        var doc = TextDocument.CreateEmpty();
        var originalFonts = (doc.Theme.HeadingFont, doc.Theme.BodyFont);
        DocumentTheme.ApplyColors(doc, source);
        doc.Theme.ColorScheme.Should().Be(Foreign);
        (doc.Theme.HeadingFont, doc.Theme.BodyFont).Should().Be(originalFonts);
        DocumentFontSet.Apply(doc, DocumentFontSet.FindByName("Georgia")!);
        DocumentEffectSet.Apply(doc, DocumentEffectSet.FindByName("Intense")!);
        doc.Theme.ColorScheme.Should().Be(Foreign);
        source.ColorScheme.Should().Be(Foreign);
    }

    [Fact]
    public void ThreeMatchingAccentsDoNotMisidentifyAForeignTwelveSlotSchemeAsAPreset()
    {
        var preset = DocumentTheme.Default;
        var scheme = preset.ColorScheme with { Dark1 = "102030", Accent5 = "556677" };
        var imported = DocumentTheme.InferPreset(scheme, preset.HeadingFont, preset.BodyFont);
        imported.Name.Should().Be("Custom");
        imported.ColorScheme.Should().Be(scheme);
    }
}
