namespace FreeW.Core.Model.Tests;

public sealed class RunLanguageCascadeTests
{
    private static RunFormatting Defaults => Languages("en-US", "ja-JP", "ar-SA");
    private static RunFormatting Explicit => Languages("fr-FR", "zh-CN", "he-IL");

    [Theory]
    [InlineData("direct")]
    [InlineData("paragraph")]
    [InlineData("character")]
    [InlineData("default-paragraph")]
    public void ExplicitTripleWinsAtEveryAuthoredLevel(string level)
    {
        var document = TextDocument.CreateEmpty(); document.DefaultRun = Defaults;
        document.Styles.Clear();
        var paragraph = new Paragraph("Mixed text"); var direct = RunFormatting.Default; string? character = null;
        if (level == "direct") direct = Explicit;
        else
        {
            var type = level == "character" ? StyleType.Character : StyleType.Paragraph;
            document.Styles["Base"] = new DocumentStyle { Id = "Base", Name = "Base", Type = type, Run = Explicit };
            document.Styles["Child"] = new DocumentStyle { Id = "Child", Name = "Child", Type = type,
                BasedOnStyleId = "Base", IsDefault = level == "default-paragraph", Run = new RunFormatting { Bold = true } };
            if (level == "character") character = "Child";
            else if (level == "paragraph") paragraph.StyleId = "Child";
        }
        var result = RunStyleCascade.Resolve(document, paragraph, direct, character);
        Triple(result).Should().Be(Triple(Explicit));
        Triple(document.DefaultRun).Should().Be(Triple(Defaults));
        if (level != "direct") Triple(document.Styles["Child"].Run).Should().Be((null, null, null));
    }

    [Fact]
    public void WholeLanguageLayerAbsentRetainsDefaultsWithoutMaterializingDirectValues()
    {
        var document = TextDocument.CreateEmpty(); document.DefaultRun = Defaults; document.Styles.Clear();
        document.Styles["Plain"] = new DocumentStyle { Id = "Plain", Name = "Plain", Run = new RunFormatting { Italic = true } };
        var paragraph = new Paragraph("Text") { StyleId = "Plain" }; var run = paragraph.Runs.Single();
        Triple(RunStyleCascade.Resolve(document, paragraph, run)).Should().Be(Triple(Defaults));
        Triple(run.Formatting).Should().Be((null, null, null));
        Triple(document.Styles["Plain"].Run).Should().Be((null, null, null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NullableModelAxesRemainIndependentWithoutClaimingPartialXmlElementSemantics(bool eastAsia)
    {
        var document = TextDocument.CreateEmpty(); document.DefaultRun = Defaults; document.Styles.Clear();
        var direct = eastAsia ? new RunFormatting { EastAsiaLanguageTag = "ko-KR" }
            : new RunFormatting { BidiLanguageTag = "fa-IR" };
        var result = RunStyleCascade.Resolve(document, new Paragraph("Text"), direct);
        result.LanguageTag.Should().Be("en-US");
        result.EastAsiaLanguageTag.Should().Be(eastAsia ? "ko-KR" : "ja-JP");
        result.BidiLanguageTag.Should().Be(eastAsia ? "ar-SA" : "fa-IR");
    }

    [Fact]
    public void AuthoredOverlayRetainsExplicitTripleAndExistingUnrelatedFormattingRules()
    {
        var inherited = Defaults with { Bold = true, FontSizePt = 16, ComplexScriptFontSizePt = 18, CharacterSpacingPt = 2 };
        var direct = Explicit with { ExplicitlyOff = RunToggleOverrides.Bold, CharacterSpacingExplicitZero = true };
        var result = RunStyleCascade.OverlayAuthored(inherited, direct);
        result.Bold.Should().BeFalse(); result.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Bold);
        result.FontSizePt.Should().Be(16); result.ComplexScriptFontSizePt.Should().Be(18);
        result.CharacterSpacingPt.Should().Be(0); result.CharacterSpacingExplicitZero.Should().BeTrue();
        Triple(result).Should().Be(Triple(Explicit)); Triple(inherited).Should().Be(Triple(Defaults));
    }

    [Fact]
    public void AuthoredEmptyLanguageLayerPreservesAllAxes()
    {
        Triple(RunStyleCascade.OverlayAuthored(Defaults, new RunFormatting { Underline = true })).Should().Be(Triple(Defaults));
    }

    private static RunFormatting Languages(string latin, string eastAsia, string bidi) =>
        new() { LanguageTag = latin, EastAsiaLanguageTag = eastAsia, BidiLanguageTag = bidi };
    private static (string? Latin, string? EastAsia, string? Bidi) Triple(RunFormatting value) =>
        (value.LanguageTag, value.EastAsiaLanguageTag, value.BidiLanguageTag);
}
