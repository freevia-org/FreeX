using System.Xml.Linq;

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
    [Fact]
    public void RawXmlProvenanceDoesNotChangeSemanticEqualityOrHashing()
    {
        var plain = DocumentTheme.InferPreset(Foreign, "Cambria", "Calibri");
        var preserved = plain with
        {
            NativeThemeXml = new XElement(A + "theme", new XElement(A + "themeElements", XElement.Parse(PaletteSource(true)))).ToString(),
            NativeThemePartName = "/word/theme/custom.xml",
            ColorScheme = plain.ColorScheme with { SourceXml = PaletteSource(true), SourcePartName = "/word/theme/custom.xml" },
        };
        preserved.Should().Be(plain);
        preserved.GetHashCode().Should().Be(plain.GetHashCode());
        preserved.ColorScheme.GetHashCode().Should().Be(plain.ColorScheme.GetHashCode());
    }

    [Fact]
    public void ExplicitColorApplicationIsRecordedEvenWhenRgbEqualityMatchesButSourceKindDiffers()
    {
        var scheme = Foreign with { SourceXml = PaletteSource(true) };
        var doc = TextDocument.CreateEmpty();
        doc.Theme = DocumentTheme.InferPreset(scheme, "Cambria", "Calibri");
        var original = doc.Theme;
        var literal = original with { ColorScheme = scheme with { SourceXml = PaletteSource(false) } };
        literal.Should().Be(original);
        var bus = new DocumentCommandBus(new Context(doc));
        bus.Execute(new DesignCatalogCommand("Theme Colors", document => DocumentTheme.ApplyColors(document, literal)));
        doc.Theme.ColorScheme.SourceXml.Should().Be(PaletteSource(false));
        bus.Undo().Should().BeTrue();
        doc.Theme.Should().BeSameAs(original);
        bus.CanUndo.Should().BeFalse();
        bus.Redo().Should().BeTrue();
        doc.Theme.ColorScheme.SourceXml.Should().Be(PaletteSource(false));
        bus.CanRedo.Should().BeFalse();
    }

    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static string PaletteSource(bool system)
    {
        string[] names = ["dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];
        string[] values = ["102030", "F0F1F2", "203040", "E0E1E2", "116699", "227744", "883355", "AA6633", "556677", "668899", "1234AB", "7654AB"];
        return new XElement(A + "clrScheme", new XAttribute("name", "Foreign palette"),
            names.Select((name, index) => new XElement(A + name,
                system && index == 0
                    ? new XElement(A + "sysClr", new XAttribute("val", "windowText"), new XAttribute("lastClr", values[index]))
                    : new XElement(A + "srgbClr", new XAttribute("val", values[index]))))).ToString();
    }

    private sealed record Context(TextDocument Document) : IDocumentCommandContext;

}
