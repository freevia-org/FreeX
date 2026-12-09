using FluentAssertions;
using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class QuickPartRunFormattingBridgeTests
{
    [Fact]
    public void SourceParagraphAppearanceSurvivesADifferentDestinationParagraphStyle()
    {
        var source = Document("Source Face", 11, "#123456");
        source.Styles["Source"] = new DocumentStyle { Id = "Source", Name = "Source", Run = new RunFormatting
            { FontSizePt = 18, Italic = true, ColorHex = "#226644" } };
        var paragraph = new Paragraph { StyleId = "Source", Runs = { new Run("retained", new RunFormatting { Underline = true }) } };
        source.Blocks.Add(paragraph);
        var destination = Document("Destination Face", 30, "#AA0000");
        var target = Target(destination, new RunFormatting { Bold = true, Strikethrough = true, AllCaps = true, SmallCaps = true, Rtl = true });
        var originalSource = paragraph.Runs[0].Formatting;
        var originalTarget = target.Formatting;

        QuickPartRunFormattingBridge.TryProject(source, paragraph, paragraph.Runs[0], destination, target, null,
            out var direct, out var reason).Should().BeTrue();
        reason.Should().BeNull();
        var actual = RunStyleCascade.Resolve(destination, target, direct);
        actual.FontFamily.Should().Be("Source Face"); actual.FontSizePt.Should().Be(18);
        actual.ColorHex.Should().Be("#226644"); actual.Italic.Should().BeTrue(); actual.Underline.Should().BeTrue();
        actual.Bold.Should().BeFalse(); actual.Strikethrough.Should().BeFalse();
        actual.AllCaps.Should().BeFalse(); actual.SmallCaps.Should().BeFalse(); actual.Rtl.Should().BeFalse();
        direct.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Bold).And.HaveFlag(RunToggleOverrides.Rtl);
        paragraph.Runs[0].Formatting.Should().BeSameAs(originalSource); target.Formatting.Should().BeSameAs(originalTarget);
        target.StyleId.Should().Be("Destination"); paragraph.StyleId.Should().Be("Source");
        source.Styles.Should().ContainSingle(); destination.Styles.Should().ContainSingle();
    }

    [Fact]
    public void DefaultSpacingAndOpenTypeValuesOverrideInheritedDestinationValues()
    {
        var source = Document("Face", 12, "#000000"); var paragraph = new Paragraph("plain"); source.Blocks.Add(paragraph);
        var destination = Document("Face", 12, "#000000");
        var target = Target(destination, new RunFormatting { CharacterSpacingPt = 2, PositionPt = 3,
            CharacterScalePercent = 80, KerningMinSizePt = 16, Ligatures = LigatureMode.Historical,
            NumberForm = NumberForm.OldStyle, NumberSpacing = NumberSpacing.Tabular });
        QuickPartRunFormattingBridge.TryProject(source, paragraph, paragraph.Runs[0], destination, target, null,
            out var direct, out _).Should().BeTrue();
        direct.CharacterSpacingExplicitZero.Should().BeTrue(); direct.PositionExplicitZero.Should().BeTrue();
        var actual = RunStyleCascade.Resolve(destination, target, direct);
        actual.CharacterSpacingPt.Should().Be(0); actual.PositionPt.Should().Be(0); actual.CharacterScalePercent.Should().Be(100);
        actual.KerningMinSizePt.Should().Be(0); actual.Ligatures.Should().Be(LigatureMode.NoneExplicit);
        actual.NumberForm.Should().Be(NumberForm.DefaultExplicit); actual.NumberSpacing.Should().Be(NumberSpacing.DefaultExplicit);
    }

    [Fact]
    public void MappedCharacterStyleDoesNotReplaceTheCapturedAppearanceOrMutateTheCatalog()
    {
        var source = Document("Source", 12, "#334455"); var paragraph = new Paragraph("word"); source.Blocks.Add(paragraph);
        var destination = Document("Target", 22, "#FF0000"); var target = new Paragraph("target");
        var style = new DocumentStyle { Id = "Imported", Name = "Imported", Type = StyleType.Character, Run = new RunFormatting { Bold = true, FontSizePt = 40 } };
        destination.Styles[style.Id] = style;
        QuickPartRunFormattingBridge.TryProject(source, paragraph, paragraph.Runs[0], destination, target, style.Id,
            out var direct, out _).Should().BeTrue();
        var actual = RunStyleCascade.Resolve(destination, target, direct, style.Id);
        actual.FontFamily.Should().Be("Source"); actual.FontSizePt.Should().Be(12); actual.ColorHex.Should().Be("#334455"); actual.Bold.Should().BeFalse();
        destination.Styles.Should().ContainSingle(); destination.Styles[style.Id].Should().BeSameAs(style);
    }

    [Fact]
    public void UnexpressibleInheritedHighlightResetRefusesWithoutEditingEitherContext()
    {
        var source = Document("Face", 12, "#000000"); var paragraph = new Paragraph("visible"); source.Blocks.Add(paragraph);
        var destination = Document("Face", 12, "#000000");
        var inherited = new RunFormatting { HighlightColorHex = "#FFFF00" };
        var target = Target(destination, inherited); var before = target.Formatting;
        QuickPartRunFormattingBridge.TryProject(source, paragraph, paragraph.Runs[0], destination, target, null,
            out var direct, out var reason).Should().BeFalse();
        direct.Should().BeSameAs(RunFormatting.Default); reason.Should().NotBeNullOrWhiteSpace();
        destination.Styles["Destination"].Run.Should().BeSameAs(inherited); target.Formatting.Should().BeSameAs(before);
        paragraph.PlainText.Should().Be("visible"); target.PlainText.Should().Be("target");
    }

    [Theory]
    [InlineData("hidden")]
    [InlineData("double-strike")]
    [InlineData("superscript")]
    [InlineData("subscript")]
    public void RepresentableInheritedResetsPreserveSourceAppearanceWithoutEditingEitherContext(string effect)
    {
        var source = Document("Face", 12, "#000000"); var paragraph = new Paragraph("visible"); source.Blocks.Add(paragraph);
        var sourceRaw = paragraph.Runs[0].Formatting;
        var destination = Document("Face", 12, "#000000");
        var inherited = effect switch
        {
            "hidden" => new RunFormatting { Hidden = true },
            "double-strike" => new RunFormatting { DoubleStrikethrough = true },
            "superscript" => new RunFormatting { VerticalAlign = VerticalAlign.Superscript },
            "subscript" => new RunFormatting { VerticalAlign = VerticalAlign.Subscript },
            _ => throw new ArgumentOutOfRangeException(nameof(effect)),
        };
        var target = Target(destination, inherited); var before = target.Formatting; var style = destination.Styles["Destination"];
        QuickPartRunFormattingBridge.TryProject(source, paragraph, paragraph.Runs[0], destination, target, null,
            out var direct, out var reason).Should().BeTrue(); reason.Should().BeNull();
        var actual = RunStyleCascade.Resolve(destination, target, direct);
        actual.Hidden.Should().BeFalse(); actual.DoubleStrikethrough.Should().BeFalse(); actual.VerticalAlign.Should().Be(VerticalAlign.Baseline);
        direct.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Hidden).And.HaveFlag(RunToggleOverrides.DoubleStrikethrough);
        direct.VerticalAlignExplicitBaseline.Should().BeTrue();
        destination.Styles["Destination"].Should().BeSameAs(style); style.Run.Should().BeSameAs(inherited);
        target.Formatting.Should().BeSameAs(before); target.StyleId.Should().Be("Destination");
        paragraph.Runs[0].Formatting.Should().BeSameAs(sourceRaw); paragraph.PlainText.Should().Be("visible"); target.PlainText.Should().Be("target");
    }

    [Fact]
    public void MissingMappedStyleAndNonfiniteSourceFormattingAreNotAccepted()
    {
        var source = Document("Face", 12, "#000000"); var paragraph = new Paragraph("source"); source.Blocks.Add(paragraph);
        var destination = Document("Face", 12, "#000000"); var target = new Paragraph("target");
        QuickPartRunFormattingBridge.TryProject(source, paragraph, paragraph.Runs[0], destination, target, "Missing",
            out _, out _).Should().BeFalse();
        paragraph.Runs[0].Formatting = new RunFormatting { FontSizePt = double.NaN };
        QuickPartRunFormattingBridge.TryProject(source, paragraph, paragraph.Runs[0], destination, target, null,
            out _, out _).Should().BeFalse();
        destination.Styles.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnresolvedSourceThemePropertiesRefuseInsteadOfBindingToTheDestination(bool color)
    {
        var source = Document("Face", 12, "#000000");
        source.DefaultRun = RunFormatting.Default;
        var raw = color
            ? new RunFormatting { ThemeColor = new WordThemeColor("accent1", "auto") }
            : new RunFormatting { ThemeFonts = new RunThemeFontTokens(EastAsia: "unknown") };
        var paragraph = new Paragraph { Runs = { new Run("source", raw) } }; source.Blocks.Add(paragraph);
        var destination = Document("Target", 20, "#FFFFFF"); var target = new Paragraph("target");
        QuickPartRunFormattingBridge.TryProject(source, paragraph, paragraph.Runs[0], destination, target, null,
            out var projected, out var reason).Should().BeFalse();
        projected.Should().BeSameAs(RunFormatting.Default); reason.Should().NotBeNullOrWhiteSpace();
        paragraph.Runs[0].Formatting.Should().BeSameAs(raw); target.PlainText.Should().Be("target");
    }

    private static TextDocument Document(string font, double size, string color)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Styles.Clear();
        document.DefaultRun = new RunFormatting { FontFamily = font, FontSizePt = size, ColorHex = color, LanguageTag = "en-US" };
        return document;
    }

    private static Paragraph Target(TextDocument document, RunFormatting formatting)
    {
        document.Styles["Destination"] = new DocumentStyle { Id = "Destination", Name = "Destination", Run = formatting };
        var paragraph = new Paragraph("target") { StyleId = "Destination" }; document.Blocks.Add(paragraph); return paragraph;
    }
}
